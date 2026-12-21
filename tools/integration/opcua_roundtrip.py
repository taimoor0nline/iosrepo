"""Isolated OPC UA read-only protocol and pinned trust fixture."""
import asyncio
import datetime as dt
import ipaddress
import json
import logging
from pathlib import Path
import secrets
import socket
import tempfile

from asyncua import Server, ua
from asyncua.crypto.permission_rules import User, UserRole
from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from cryptography.x509.oid import ExtendedKeyUsageOID, NameOID

from mqtt_relay import normalize
from opcua_observe import observe

NS = "urn:axonforge:opcua:fixture"
SERVER = "urn:axonforge:opcua:fixture:server"
CLIENT = "urn:axonforge:opcua:fixture:client"


def endpoint():
    with socket.socket() as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    return f"opc.tcp://127.0.0.1:{port}/fixture"


def cert_pair(root, label, uri, server):
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, label)])
    now = dt.datetime.now(dt.timezone.utc)
    cert = (x509.CertificateBuilder().subject_name(name).issuer_name(name)
            .public_key(key.public_key()).serial_number(x509.random_serial_number())
            .not_valid_before(now-dt.timedelta(minutes=5)).not_valid_after(now+dt.timedelta(days=1))
            .add_extension(x509.SubjectAlternativeName([x509.UniformResourceIdentifier(uri),
                x509.IPAddress(ipaddress.ip_address("127.0.0.1"))]), critical=False)
            .add_extension(x509.BasicConstraints(ca=False, path_length=None), critical=True)
            .add_extension(x509.KeyUsage(digital_signature=True, content_commitment=True, key_encipherment=True,
                data_encipherment=True, key_agreement=False, key_cert_sign=False, crl_sign=False,
                encipher_only=False, decipher_only=False), critical=True)
            .add_extension(x509.ExtendedKeyUsage([ExtendedKeyUsageOID.SERVER_AUTH if server else ExtendedKeyUsageOID.CLIENT_AUTH]), critical=False)
            .sign(key, hashes.SHA256()))
    cert_path, key_path = root / (label+".der"), root / (label+".key.der")
    cert_path.write_bytes(cert.public_bytes(serialization.Encoding.DER))
    key_path.write_bytes(key.private_bytes(serialization.Encoding.DER, serialization.PrivateFormat.PKCS8, serialization.NoEncryption()))
    cert_path.chmod(0o600)
    key_path.chmod(0o600)
    return cert_path, key_path


def config(url):
    return {"sourceKind":"fixture", "endpoint":url, "namespaceUri":NS, "identifier":"temperature",
            "unit":"Cel", "minIntervalSeconds":1, "maxSourceAgeSeconds":60}


async def make_temp(server):
    # Deliberately change the namespace index. The observer must resolve the URI.
    await server.register_namespace("urn:axonforge:unused")
    index = await server.register_namespace(NS)
    await server.nodes.objects.add_variable(ua.NodeId("temperature", index), "Fixture temperature", 23.75)


async def check_read(mapping):
    results = []
    await observe(mapping, results.append)
    assert len(results)==1
    payload = json.loads(normalize(results[0].encode(), mapping["unit"], dt.datetime.now(dt.timezone.utc)))
    assert payload["value"] == 23.75 and payload["quality"] == "uncertain" and payload["unit"]=="Cel"


async def denied(mapping):
    received=[]
    try:
        await observe(mapping, received.append)
    except Exception:
        assert not received, "Rejected fixture must not produce observations"
    else:
        raise AssertionError("Unexpectedly accepted OPC UA fixture")


async def main():
    logging.disable(logging.CRITICAL)
    insecure = Server()
    await insecure.init()
    url = endpoint()
    insecure.set_endpoint(url)
    insecure.set_security_policy([ua.SecurityPolicyType.NoSecurity])
    await make_temp(insecure)
    async with insecure:
        await check_read(config(url))
        await denied({**config(url), "namespaceUri":"urn:axonforge:absent"})
        await denied({**config(url), "identifier":"missing"})

    with tempfile.TemporaryDirectory() as temp:
        root=Path(temp)
        server_cert,server_key=cert_pair(root,"server",SERVER,True)
        client_cert,client_key=cert_pair(root,"client",CLIENT,False)
        wrong_cert,_=cert_pair(root,"wrong-peer",SERVER,True)
        username="observer"
        password=secrets.token_urlsafe(32)

        class FixtureUsers:
            def get_user(self, iserver, username=None, password=None, certificate=None):
                if username == "observer" and password == expected_password:
                    return User(role=UserRole.User)
                return None

        expected_password=password
        credentials=root/"credentials.json"
        credentials.write_text(json.dumps({"username":username,"password":password}))
        credentials.chmod(0o600)
        secured=Server(user_manager=FixtureUsers())
        await secured.init()
        await secured.set_application_uri(SERVER)
        secure_url=endpoint()
        secured.set_endpoint(secure_url)
        await secured.load_certificate(server_cert.read_bytes())
        await secured.load_private_key(server_key.read_bytes())
        secured.set_security_policy([ua.SecurityPolicyType.Basic256Sha256_SignAndEncrypt])
        secured.set_identity_tokens([ua.UserNameIdentityToken])
        await make_temp(secured)
        mapping={**config(secure_url),"security":{
            "serverCertificateFile":str(server_cert), "clientCertificateFile":str(client_cert),
            "clientKeyFile":str(client_key), "credentialsFile":str(credentials),
            "serverApplicationUri":SERVER, "clientApplicationUri":CLIENT
        }}
        async with secured:
            await check_read(mapping)
            await denied({**mapping,"security":{**mapping["security"],"serverCertificateFile":str(wrong_cert)}})
            await denied({**mapping,"security":{**mapping["security"],"serverApplicationUri":"urn:wrong"}})
            credentials.write_text(json.dumps({"username":username,"password":"wrong-fixture-password"}))
            await denied(mapping)
        # A closed fixture must fail, not emit a cached value.
        await denied(mapping)
    print("OPC UA fixture passed: exact namespace/node, scalar data, pinned SignAndEncrypt peer, credentials, bad pin and disconnect rejection")


if __name__ == "__main__":
    asyncio.run(main())
