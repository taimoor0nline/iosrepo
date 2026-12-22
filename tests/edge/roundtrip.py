"""Real API/Rust client TLS round trip; disposable test PostgreSQL only."""
import base64
import hashlib
import datetime
import http.server
import json
import os
from pathlib import Path
import secrets
import ssl
import socketserver
import struct
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.request
import uuid
from mqtt_broker import tls_broker_roundtrip

def api(origin, path, method="GET", body=None, scheme=None, token=None, expected=200):
    headers = {"Accept": "application/json"}
    if body is not None:
        headers["Content-Type"] = "application/json"
    if token is not None:
        headers["Authorization"] = scheme + " " + token
    req = urllib.request.Request(origin + "/api/v1/" + path, method=method,
        headers=headers, data=json.dumps(body).encode() if body is not None else None)
    try:
        with urllib.request.urlopen(req, timeout=5) as response:
            assert response.status == expected, (path, response.status)
            data = response.read()
            return json.loads(data) if data else None
    except urllib.error.HTTPError as error:
        assert error.code == expected, (path, error.code)
        return None

def main():
    assert os.environ.get("ConnectionStrings__Registry"), "Use a new disposable database"
    binary = os.environ.get("AXONFORGE_TEST_API_DLL", "src/Robotics.Api/bin/Debug/net10.0/Robotics.Api.dll")
    rust = os.environ.get("AXONFORGE_TEST_EDGE_BIN", "native/target/debug/edge-agent")
    with tempfile.TemporaryDirectory(prefix="axonforge-edge-") as tmp:
        root = Path(tmp)
        key = root / "signer.pem"
        pub = root / "signer.pub.pem"
        ca_key = root / "ca-key.pem"
        ca_cert = root / "ca-cert.pem"
        csr = root / "leaf.csr"
        ext = root / "leaf.ext"
        tls_key = root / "tls-key.pem"
        tls_cert = root / "tls-cert.pem"
        def openssl(*args):
            subprocess.run(["openssl", *map(str,args)], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        openssl("genpkey","-algorithm","EC","-pkeyopt","ec_paramgen_curve:P-256","-out",key)
        openssl("pkey","-in",key,"-pubout","-out",pub)
        openssl("req","-x509","-newkey","rsa:2048","-nodes","-days","1","-subj","/CN=AxonForge fixture CA",
            "-addext","basicConstraints=critical,CA:TRUE","-addext","keyUsage=critical,keyCertSign,cRLSign",
            "-keyout",ca_key,"-out",ca_cert)
        openssl("req","-new","-newkey","rsa:2048","-nodes","-subj","/CN=localhost","-keyout",tls_key,"-out",csr)
        ext.write_text("basicConstraints=critical,CA:FALSE\nkeyUsage=critical,digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\nsubjectAltName=DNS:localhost,IP:127.0.0.1\n")
        openssl("x509","-req","-in",csr,"-CA",ca_cert,"-CAkey",ca_key,"-CAcreateserial","-days","1",
            "-extfile",ext,"-out",tls_cert)
        import socket
        with socket.socket() as sock:
            sock.bind(("127.0.0.1",0))
            api_origin = "http://127.0.0.1:" + str(sock.getsockname()[1])
        env = {**os.environ, "Edge__Enabled": "true", "Edge__SigningKeyPath": str(key),
            "AXONFORGE_BOOTSTRAP_ORG": str(uuid.uuid4()),"AXONFORGE_BOOTSTRAP_WORKSPACE": str(uuid.uuid4()),
            "AXONFORGE_BOOTSTRAP_USERNAME": "edge-fixture-" + secrets.token_hex(4),
            "AXONFORGE_BOOTSTRAP_DISPLAY_NAME": "Edge fixture", "AXONFORGE_BOOTSTRAP_PASSWORD": secrets.token_urlsafe(32),
            "Logging__LogLevel__Default": "Warning"}
        # The dedicated edge CI job supplies a fresh PostgreSQL database.
        # The script only uses the explicitly configured disposable connection.
        for cmd in ("--migrate","--bootstrap-identity"):
            subprocess.run(["dotnet",binary,cmd],env=env,check=True,stdout=subprocess.DEVNULL)
        process = subprocess.Popen(["dotnet",binary,"--urls",api_origin],env=env,stdout=subprocess.DEVNULL)
        server = None
        try:
            for i in range(100):
                try:
                    api(api_origin,"identity/me",expected=401)
                    break
                except (urllib.error.URLError, ConnectionError):
                    time.sleep(.1)
            else:
                raise AssertionError("API did not start")
            session = api(api_origin,"identity/login","POST",{"username":env["AXONFORGE_BOOTSTRAP_USERNAME"],"password":env["AXONFORGE_BOOTSTRAP_PASSWORD"]})["token"]
            site = api(api_origin,"workspace/sites","POST",{"code":"S","name":"Fixture site"},"Bearer",session,201)["id"]
            reg = api(api_origin,"edge-management","POST",{"siteId":site,"code":"GW","name":"Fixture gateway"},"Bearer",session,201)
            asset = api(api_origin,"assets","POST",{"siteId":site,"code":"FIX-MOTOR","name":"Fixture motor","status":"planned"},"Bearer",session,201)["id"]
            channel = api(api_origin,"channels","POST",{"assetId":asset,"gatewayId":reg["id"],"code":"TEMP",
                "name":"Fixture temperature","protocol":"mqtt","sourceRef":"fixture.temperature","unit":"Cel",
                "sourceKind":"fixture","minIntervalSeconds":5},"Bearer",session,201)
            approved=api(api_origin,"channels/"+channel["id"]+"/approve","POST",
                {"version":channel["version"],"approvalReference":"SIMULATOR-R06"},"Bearer",session)
            drop_upload = threading.Event()
            drop_acknowledgement = threading.Event()
            replay_configuration = []

            class Proxy(http.server.BaseHTTPRequestHandler):
                def log_message(self,*args): pass
                def forward(self):
                    size = int(self.headers.get("Content-Length","0"))
                    assert size <= 65536
                    data = self.rfile.read(size) if size else None
                    req = urllib.request.Request(api_origin+self.path,method=self.command,data=data,
                        headers={k:v for k,v in self.headers.items() if k.lower() in ("authorization","content-type","accept")})
                    try:
                        response=urllib.request.urlopen(req,timeout=5)
                    except urllib.error.HTTPError as e:
                        response=e
                    with response:
                        data=response.read()
                        if self.path == "/api/v1/edge/configuration/acknowledgement" and response.status==204 and drop_acknowledgement.is_set():
                            drop_acknowledgement.clear()
                            self.close_connection=True
                            return  # Durable receipt committed; the client must retry safely.
                        if self.path == "/api/v1/edge/configuration" and replay_configuration:
                            data=json.dumps(replay_configuration.pop()).encode()

                        if self.path == "/api/v1/edge/observations" and response.status==200 and drop_upload.is_set():
                            drop_upload.clear()
                            self.close_connection=True
                            return  # Commit succeeded but receipt was lost.
                        self.send_response(response.status)
                        self.send_header("Content-Type",response.headers.get("Content-Type","application/json"))
                        self.send_header("Content-Length",str(len(data)))
                        self.end_headers()
                        self.wfile.write(data)
                do_GET = do_POST = forward
            ctx=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
            ctx.load_cert_chain(tls_cert,tls_key)
            def start(port=0):
                srv=http.server.ThreadingHTTPServer(("127.0.0.1",port),Proxy)
                srv.socket=ctx.wrap_socket(srv.socket,server_side=True)
                thread=threading.Thread(target=srv.serve_forever,daemon=True)
                thread.start()
                return srv
            server=start()
            port=server.server_address[1]
            state_dir = root / "state"
            client_env={**os.environ, "AXONFORGE_EDGE_ORIGIN":"https://127.0.0.1:"+str(port),
                "AXONFORGE_EDGE_SIGNING_PUBLIC_KEY":str(pub),"AXONFORGE_EDGE_CA":str(ca_cert),
                "AXONFORGE_EDGE_STATE_DIR":str(state_dir)}
            def run(command, stdin=None):
                result=subprocess.run([rust,command], input=stdin,text=True,env=client_env,capture_output=True,timeout=20)
                assert result.returncode == 0, (command, result.stderr)
                return result.stdout.strip()
            def refuse(command, sample):
                result=subprocess.run([rust,command], input=json.dumps(sample)+"\n",text=True,
                    env=client_env,capture_output=True,timeout=20)
                assert result.returncode != 0, "Invalid local sample was accepted"
            run("enroll",reg["enrollmentCode"]+"\n")
            assert run("once") == "online"
            detail=api(api_origin,"edge-management/"+reg["id"],scheme="Bearer",token=session)
            assert detail["connection"]=="online" and detail["quality"]=="good"
            # INT-41: legacy enrollment is unchanged until an administrator explicitly
            # approves a managed read-only configuration policy. The real Rust cycle
            # verifies, persists and acknowledges the exact signed payload.
            release=api(api_origin,"edge-releases","POST",
                {"edgeId":reg["id"],"expectedGatewayVersion":reg["version"],"previousReleaseId":None,"leaseHours":1,
                 "approvalReference":"FIXTURE-EDGE-RELEASE-1"},"Bearer",session,201)["id"]
            assert api(api_origin,"edge-releases/"+release,scheme="Bearer",token=session)["status"]=="pending"
            drop_acknowledgement.set()
            assert run("once")=="offline"
            assert not drop_acknowledgement.is_set()
            first=api(api_origin,"edge-releases/"+release,scheme="Bearer",token=session)
            assert first["status"]=="acknowledged"
            assert run("once")=="online"
            first_retry=api(api_origin,"edge-releases/"+release,scheme="Bearer",token=session)
            assert first_retry["acknowledgedAt"]==first["acknowledgedAt"]
            cached=json.loads((state_dir/"state.json").read_text())["configuration"]
            assert hashlib.sha256(base64.b64decode(cached["payload"])).hexdigest()==first["payloadSha256"]
            new=api(api_origin,"edge-releases","POST",
                {"edgeId":reg["id"],"expectedGatewayVersion":reg["version"],"previousReleaseId":release,"leaseHours":6,
                 "approvalReference":"FIXTURE-EDGE-RELEASE-2"},"Bearer",session,201)["id"]
            assert run("once")=="online"
            assert api(api_origin,"edge-releases/"+new,scheme="Bearer",token=session)["status"]=="acknowledged"
            assert api(api_origin,"edge-releases/"+release,scheme="Bearer",token=session)["status"]=="superseded"
            replay_configuration.append(cached)
            assert run("once")=="configuration-unavailable", "Older signed release was accepted"
            assert run("once")=="online"
            server.shutdown();server.server_close();server=None
            assert run("once")=="offline"
            observed=datetime.datetime.now(datetime.timezone.utc)-datetime.timedelta(minutes=10)
            sample={"channelId":channel["id"],"approvedRevision":approved["version"],
                "observedAt":observed.isoformat(),"value":27.25,"quality":"good"}
            # A local read-only simulator can enqueue while disconnected. This command creates
            # an observation, not a machine command. The server is deliberately unreachable.
            refuse("queue",{**sample,"channelId":str(uuid.uuid4())})
            refuse("queue",{**sample,"approvedRevision":str(uuid.uuid4())})
            refuse("queue",{**sample,"quality":"invalid"})
            assert run("queue",json.dumps(sample)+"\n") == "queued"
            refuse("queue",sample)  # Duplicate time violates approved minimum interval.
            assert run("once")=="offline"
            sample["observedAt"]=(observed+datetime.timedelta(seconds=5)).isoformat()
            sample["value"]=28.5
            assert run("queue",json.dumps(sample)+"\n") == "queued"
            assert api(api_origin,"observations",scheme="Bearer",token=session)["totalCount"]==0
            server=start(port)
            drop_upload.set()
            assert run("once")=="offline"
            assert not drop_upload.is_set(), "Lost-receipt fixture did not run"
            # The same durable sequence is retried after process restart; no duplicate database row.
            assert run("once")=="online"
            page=api(api_origin,"observations?channelId="+channel["id"],scheme="Bearer",token=session)
            assert page["totalCount"]==2 and sorted(row["value"] for row in page["items"])==[27.25,28.5]
            assert all(row["sourceKind"]=="fixture" for row in page["items"])
            assert run("once")=="online"
            assert api(api_origin,"observations?channelId="+channel["id"],scheme="Bearer",token=session)["totalCount"]==2
            # A backlog larger than one request is drained in up to four 10-sample
            # batches. The remainder persists across the next process invocation.
            for i in range(2,47):
                pending_sample={**sample,"observedAt":(observed+datetime.timedelta(seconds=5*i)).isoformat(),"value":float(i)}
                assert run("queue",json.dumps(pending_sample)+"\n")=="queued"
            stats=json.loads(run("queue-status"))
            assert stats["pending"]==45 and stats["remainingCapacity"]==19 and stats["maximumSamplesPerCycle"]==40
            assert stats["oldestObservedAt"] is not None
            assert run("once")=="online"
            stats=json.loads(run("queue-status"))
            assert stats["pending"]==5
            assert run("once")=="online"
            assert json.loads(run("queue-status"))["pending"]==0
            assert api(api_origin,"observations?channelId="+channel["id"],scheme="Bearer",token=session)["totalCount"]==47
            # Independent Modbus TCP fixture: the only accepted requests are explicit
            # input/holding-register reads. No write function can pass this fixture.
            mb_requests = []
            class ModbusFixture(socketserver.StreamRequestHandler):
                def handle(self):
                    self.request.settimeout(3)
                    header=self.rfile.read(7)
                    if len(header)!=7: return
                    transaction,protocol,length,unit=struct.unpack(">HHHB",header)
                    body=self.rfile.read(length-1)
                    mb_requests.append((protocol,unit,body))
                    if protocol!=0 or unit!=1: return
                    if body==struct.pack(">BHH",4,10,1):
                        self.wfile.write(struct.pack(">HHHBBBH",transaction,0,5,unit,4,2,1234))
                    elif body==struct.pack(">BHH",3,20,2):
                        self.wfile.write(struct.pack(">HHHBBBi",transaction,0,7,unit,3,4,-123456))
            with socketserver.TCPServer(("127.0.0.1",0),ModbusFixture) as modbus:
                worker=threading.Thread(target=modbus.serve_forever,daemon=True)
                worker.start()
                try:
                    mapping=api(api_origin,"channels","POST",{"assetId":asset,"gatewayId":reg["id"],"code":"PRESS",
                        "name":"Fixture pressure","protocol":"modbus-tcp","sourceRef":"fixture.modbus.pressure",
                        "unit":"kPa","sourceKind":"fixture","minIntervalSeconds":5},"Bearer",session,201)
                    api(api_origin,"channels/"+mapping["id"]+"/approve","POST",{"version":mapping["version"],
                        "approvalReference":"SIMULATOR-R07"},"Bearer",session)
                    assert run("once")=="online"
                    local_config=root/"local-connectors.json"
                    local_config.write_text(json.dumps([{"sourceRef":"fixture.modbus.pressure","protocol":"modbus-tcp",
                        "sourceKind":"fixture","endpoint":"127.0.0.1:"+str(modbus.server_address[1]),
                        "unitId":1,"register":10,"scale":0.1,"unit":"kPa"}]))
                    local_config.chmod(0o600)
                    client_env["AXONFORGE_EDGE_CONNECTORS"]=str(local_config)
                    server.shutdown();server.server_close();server=None
                    config=json.loads(local_config.read_text())
                    config[0]["unit"]="wrong-unit"
                    local_config.write_text(json.dumps(config))
                    refuse("collect",{})
                    assert not mb_requests, "Mismatched unit must fail before device read"
                    config[0]["unit"]="kPa"
                    local_config.write_text(json.dumps(config))
                    assert run("collect")=="collected 1"
                    assert mb_requests==[(0,1,struct.pack(">BHH",4,10,1))]
                    assert api(api_origin,"observations?channelId="+mapping["id"],scheme="Bearer",token=session)["totalCount"]==0
                    server=start(port)
                    assert run("once")=="online"
                    history=api(api_origin,"observations?channelId="+mapping["id"],scheme="Bearer",token=session)
                    assert history["totalCount"]==1
                    assert abs(history["items"][0]["value"]-123.4)<0.000001
                    assert history["items"][0]["sourceKind"]=="fixture"
                    # A running gateway must continue sampling while WAN is down.
                    time.sleep(5.1)
                    server.shutdown();server.server_close();server=None
                    daemon=subprocess.Popen([rust,"run"],env=client_env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
                    try:
                        for _ in range(100):
                            state=json.loads((state_dir/"state.json").read_text())
                            if len(state["queue"]["pending"])==1: break
                            assert daemon.poll() is None, "Gateway exited during offline acquisition"
                            time.sleep(0.1)
                        else: raise AssertionError("Running gateway did not persist simulator sample while offline")
                        assert len(mb_requests)==2
                    finally:
                        daemon.terminate()
                        try: daemon.wait(5)
                        except subprocess.TimeoutExpired: daemon.kill();daemon.wait()
                    server=start(port)
                    assert run("once")=="online"
                    assert api(api_origin,"observations?channelId="+mapping["id"],scheme="Bearer",token=session)["totalCount"]==2
                    # Explicit signed 32-bit holding-register read; never a write.
                    signed=api(api_origin,"channels","POST",{"assetId":asset,"gatewayId":reg["id"],"code":"SIGNED",
                        "name":"Fixture signed reading","protocol":"modbus-tcp","sourceRef":"fixture.modbus.signed",
                        "unit":"kPa","sourceKind":"fixture","minIntervalSeconds":5},"Bearer",session,201)
                    api(api_origin,"channels/"+signed["id"]+"/approve","POST",{"version":signed["version"],
                        "approvalReference":"SIMULATOR-R07-I32"},"Bearer",session)
                    assert run("once")=="online"
                    config=[{"sourceRef":"fixture.modbus.signed","protocol":"modbus-tcp",
                        "sourceKind":"fixture","endpoint":"127.0.0.1:"+str(modbus.server_address[1]),
                        "unitId":1,"register":65535,"registerTable":"holding","registerFormat":"i32-be","scale":0.01,"unit":"kPa"}]
                    local_config.write_text(json.dumps(config))
                    refuse("collect",{})
                    config[0]["register"]=20
                    local_config.write_text(json.dumps(config))
                    assert run("collect")=="collected 1"
                    assert mb_requests[-1]==(0,1,struct.pack(">BHH",3,20,2))
                    assert run("once")=="online"
                    signed_history=api(api_origin,"observations?channelId="+signed["id"],scheme="Bearer",token=session)
                    assert signed_history["totalCount"]==1 and abs(signed_history["items"][0]["value"]+1234.56)<0.000001
                    assert signed_history["items"][0]["sourceKind"]=="fixture"
                    del client_env["AXONFORGE_EDGE_CONNECTORS"]
                finally:
                    modbus.shutdown()
                    worker.join(timeout=5)
            tls_broker_roundtrip(root, ca_cert, tls_cert, tls_key, root/"mqtt-connectors.json",
                client_env, rust, run, refuse, api, api_origin, session, asset, reg["id"])
            # A documented RTU bridge mapping must survive the actual edge channel parser.
            bridge=api(api_origin,"channels","POST",{"assetId":asset,"gatewayId":reg["id"],"code":"BRIDGE",
                "name":"RTU bridge fixture","protocol":"modbus-rtu","sourceRef":"fixture.rtu.bridge",
                "unit":"Cel","sourceKind":"fixture","minIntervalSeconds":5},"Bearer",session,201)
            api(api_origin,"channels/"+bridge["id"]+"/approve","POST",{"version":bridge["version"],
                "approvalReference":"RTU-BRIDGE-FIXTURE"},"Bearer",session)
            assert run("once")=="online"
            api(api_origin,"edge-management/"+reg["id"]+"/revoke","POST",{"version":reg["version"]},"Bearer",session)
            assert run("once")=="revoked"
            assert run("once")=="revoked"
            refuse("queue",{**sample,"observedAt":datetime.datetime.now(datetime.timezone.utc).isoformat()})
            assert (state_dir/"state.json").stat().st_mode & 0o077 == 0
            print("Rust edge agent: TLS enrollment, signed configuration, durable offline observations, lost-receipt recovery, restart, and revocation passed")
            # Native desktop CLI uses the exact same runtime as the GUI, but a
            # separate enrollment and durable state. Test the real server path.
            desktop_bin=os.environ.get("AXONFORGE_TEST_DESKTOP_BIN","native/target/debug/axonforge-desktop-cli")
            desktop=api(api_origin,"edge-management","POST",{"siteId":site,"code":"DESKTOP","name":"Desktop simulation fixture"},"Bearer",session,201)
            def add_desktop_channel(code,source):
                record=api(api_origin,"channels","POST",{"assetId":asset,"gatewayId":desktop["id"],"code":code,
                    "name":"Desktop "+source,"protocol":"mqtt","sourceRef":"desktop."+source,"unit":"Cel",
                    "sourceKind":source,"minIntervalSeconds":1},"Bearer",session,201)
                rev=api(api_origin,"channels/"+record["id"]+"/approve","POST",{"version":record["version"],"approvalReference":"DESKTOP-FIXTURE"},"Bearer",session)
                return {"channelId":record["id"],"approvedRevision":rev["version"],"value":31.5}
            simulated=add_desktop_channel("DESK-SIM","fixture")
            measured=add_desktop_channel("DESK-MEASURED","measured")
            desktop_dir=root/"desktop-state"
            desktop_env={**client_env,"AXONFORGE_DESKTOP_STATE_DIR":str(desktop_dir)}
            def desk(cmd, data=None, ok=True):
                res=subprocess.run([desktop_bin,cmd],input=data,text=True,env=desktop_env,capture_output=True,timeout=30)
                assert (res.returncode==0)==ok,(cmd,res.stderr)
                return res.stdout.strip()
            assert desk("enroll",desktop["enrollmentCode"]+"\n")=="enrolled"
            assert desk("sync")=="online"
            snapshot=json.loads(desk("status"))
            assert snapshot["identity"]["deviceId"]==desktop["id"]
            assert len(snapshot["fixtureChannels"])==1 and snapshot["fixtureChannels"][0]["id"]==simulated["channelId"]
            assert "ad_" not in json.dumps(snapshot)
            desk("queue-fixture",json.dumps(measured),False)
            desk("queue-fixture",json.dumps({**simulated,"approvedRevision":str(uuid.uuid4())}),False)
            server.shutdown();server.server_close();server=None
            assert desk("sync")=="offline"
            assert desk("queue-fixture",json.dumps(simulated))=="queued"
            assert json.loads(desk("status"))["queue"]["pending"]==1
            server=start(port)
            assert desk("sync")=="online"
            assert json.loads(desk("status"))["queue"]["pending"]==0
            rows=api(api_origin,"observations?channelId="+simulated["channelId"],scheme="Bearer",token=session)["items"]
            assert len(rows)==1 and rows[0]["sourceKind"]=="fixture" and rows[0]["value"]==31.5
            # Native RTU serial collection against a disposable Unix PTY,
            # approved as a fixture (never a physical measurement).
            import pty
            import select
            serial_channel=api(api_origin,"channels","POST",{"assetId":asset,"gatewayId":desktop["id"],"code":"DESK-RTU",
                "name":"Desktop RTU fixture","protocol":"modbus-rtu","sourceRef":"desktop.rtu","unit":"Cel",
                "sourceKind":"fixture","minIntervalSeconds":5},"Bearer",session,201)
            serial_revision=api(api_origin,"channels/"+serial_channel["id"]+"/approve","POST",{"version":serial_channel["version"],
                "approvalReference":"PTY-RTU-FIXTURE"},"Bearer",session)
            assert desk("sync")=="online"
            def rtu_frame(payload):
                crc=0xffff
                for byte in payload:
                    crc ^= byte
                    for _ in range(8):
                        crc=(crc>>1)^0xa001 if crc&1 else crc>>1
                return payload+struct.pack("<H",crc)
            master,slave=pty.openpty()
            try:
                local={"channelId":serial_channel["id"],"approvedRevision":serial_revision["version"],
                    "sourceRef":"desktop.rtu","sourceKind":"fixture","unit":"Cel","port":os.ttyname(slave),
                    "baudRate":9600,"parity":"none","stopBits":2,"unitId":1,"table":"input","register":12,
                    "format":"i16","scale":0.1}
                for override in ({"unit":"wrong"},{"sourceKind":"measured"},{"approvedRevision":str(uuid.uuid4())},{"unitId":0}):
                    desk("collect-rtu",json.dumps({**local,**override}),False)
                    assert not select.select([master],[],[],0)[0], "Unapproved mapping touched serial bus"
                def exchange(response, accepted):
                    child=subprocess.Popen([desktop_bin,"collect-rtu"],stdin=subprocess.PIPE,stdout=subprocess.PIPE,
                        stderr=subprocess.PIPE,text=True,env=desktop_env)
                    try:
                        child.stdin.write(json.dumps(local))
                        child.stdin.close()
                        child.stdin=None
                        request=b""
                        deadline=time.monotonic()+5
                        while len(request)<8:
                            assert time.monotonic()<deadline and child.poll() is None, "No bounded RTU fixture read"
                            if select.select([master],[],[],0.1)[0]:
                                request+=os.read(master,8-len(request))
                        assert request==rtu_frame(struct.pack(">B B H H",1,4,12,1)), "Unexpected serial request"
                        os.write(master,response)
                        out,err=child.communicate(timeout=5)
                        assert (child.returncode==0)==accepted,(out,err)
                        if accepted: assert out.strip()=="collected 1"
                    finally:
                        if child.poll() is None:
                            child.kill()
                            child.wait()
                response=rtu_frame(struct.pack(">BBBh",1,4,2,-123))
                exchange(response[:-1]+bytes([response[-1]^1]),False)
                assert json.loads(desk("status"))["queue"]["pending"]==0
                server.shutdown();server.server_close();server=None
                exchange(response,True)
                assert json.loads(desk("status"))["queue"]["pending"]==1
                desk("collect-rtu",json.dumps(local),False)
                assert not select.select([master],[],[],0)[0], "Interval violation touched serial bus"
                server=start(port)
                assert desk("sync")=="online"
                rtu_rows=api(api_origin,"observations?channelId="+serial_channel["id"],scheme="Bearer",token=session)["items"]
                assert len(rtu_rows)==1 and rtu_rows[0]["sourceKind"]=="fixture"
                assert abs(rtu_rows[0]["value"]+12.3)<0.000001 and rtu_rows[0]["quality"]=="uncertain"
                print("Native serial RTU PTY fixture: approved read, bad CRC rejection, offline queue, minimum interval and upload passed")
            finally:
                os.close(master)
                os.close(slave)
            api(api_origin,"edge-management/"+desktop["id"]+"/revoke","POST",{"version":desktop["version"]},"Bearer",session)
            assert desk("sync")=="revoked"
            desk("queue-fixture",json.dumps(simulated),False)
            print("Desktop agent: TLS enrollment, fixture-only channel filtering, offline restart and upload, redacted status, and revocation passed")
        finally:
            if server:
                server.shutdown();server.server_close()
            process.terminate()
            try: process.wait(10)
            except subprocess.TimeoutExpired: process.kill()

if __name__=="__main__": main()
