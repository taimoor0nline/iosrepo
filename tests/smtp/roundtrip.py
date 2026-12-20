"""Disposable STARTTLS SMTP integration fixture. Never run against a production database."""
import base64
import email
import email.policy
import json
import os
import queue
import secrets
import socket
import socketserver
import ssl
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.request
import uuid

class SmtpFixture(socketserver.StreamRequestHandler):
    def handle(self):
        secure = False
        self.wfile.write(b"220 AxonForge fixture\r\n")
        while line := self.rfile.readline():
            command = line.split(None, 1)[0].upper()
            if command in (b"EHLO", b"HELO"):
                self.wfile.write(b"250 localhost\r\n" if secure else b"250-localhost\r\n250 STARTTLS\r\n")
            elif command == b"STARTTLS":
                self.wfile.write(b"220 Ready for TLS\r\n")
                self.wfile.flush()
                encrypted = self.server.tls.wrap_socket(self.connection, server_side=True)
                self.rfile = encrypted.makefile("rb")
                self.wfile = encrypted.makefile("wb", buffering=0)
                secure = True
            elif command in (b"MAIL", b"RCPT"):
                assert secure, "SMTP envelope must never be sent in plaintext"
                self.wfile.write(b"250 OK\r\n")
            elif command == b"DATA":
                assert secure
                self.wfile.write(b"354 End with <CRLF>.<CRLF>\r\n")
                data = bytearray()
                while (part := self.rfile.readline()) not in (b".\r\n", b""):
                    data.extend(part[1:] if part.startswith(b"..") else part)
                self.server.received.put(email.message_from_bytes(data, policy=email.policy.default))
                self.wfile.write(b"250 Accepted\r\n")
            elif command == b"QUIT":
                self.wfile.write(b"221 Bye\r\n")
                return
            else:
                self.wfile.write(b"502 Unsupported\r\n")

def api_request(base, path, method="GET", data=None, token=None, expected=200):
    headers = {"Accept": "application/json"}
    if token:
        headers["Authorization"] = "Bearer " + token
    if data is not None:
        headers["Content-Type"] = "application/json"
    request = urllib.request.Request(base + "/api/v1/" + path,
        method=method, data=None if data is None else json.dumps(data).encode(), headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            assert response.status == expected, (path, response.status)
            content = response.read()
            return json.loads(content) if content else None
    except urllib.error.HTTPError as exc:
        assert exc.code == expected, (path, exc.code)
        return None

def main():
    assert os.environ.get("ConnectionStrings__Registry"), "Set a new disposable database connection"
    binary = os.environ.get("AXONFORGE_TEST_API_DLL", "src/Robotics.Api/bin/Debug/net10.0/Robotics.Api.dll")
    admin_password = secrets.token_urlsafe(32)
    replacement = secrets.token_urlsafe(32)
    with tempfile.TemporaryDirectory(prefix="axonforge-smtp-") as temp:
        cert, key = temp + "/cert.pem", temp + "/key.pem"
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes",
            "-days", "1", "-subj", "/CN=localhost", "-addext", "subjectAltName=DNS:localhost,IP:127.0.0.1",
            "-keyout", key, "-out", cert], check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        tls.load_cert_chain(cert, key)
        with socketserver.ThreadingTCPServer(("127.0.0.1", 0), SmtpFixture) as smtp:
            smtp.tls = tls
            smtp.received = queue.Queue()
            thread = threading.Thread(target=smtp.serve_forever, daemon=True)
            thread.start()
            with socket.socket() as sock:
                sock.bind(("127.0.0.1", 0))
                base = "http://127.0.0.1:" + str(sock.getsockname()[1])
            encryption_file = temp + "/email.key"
            with open(encryption_file, "w", encoding="ascii") as secret:
                secret.write(base64.b64encode(secrets.token_bytes(32)).decode() + "\n")
            os.chmod(encryption_file, 0o600)
            env = {**os.environ, "SSL_CERT_FILE": cert,
                "Email__Enabled": "true", "Email__Host": "127.0.0.1", "Email__Port": str(smtp.server_address[1]),
                "Email__Sender": "sender@example.invalid", "Email__EncryptionKeyFile": encryption_file,
                "AXONFORGE_BOOTSTRAP_ORG": str(uuid.uuid4()), "AXONFORGE_BOOTSTRAP_WORKSPACE": str(uuid.uuid4()),
                "AXONFORGE_BOOTSTRAP_USERNAME": "smtp-admin", "AXONFORGE_BOOTSTRAP_DISPLAY_NAME": "SMTP Fixture",
                "AXONFORGE_BOOTSTRAP_PASSWORD": admin_password, "Logging__LogLevel__Default": "Warning"}
            for action in ("--migrate", "--bootstrap-identity"):
                subprocess.run(["dotnet", binary, action], env=env, check=True, stdout=subprocess.DEVNULL)
            del env["AXONFORGE_BOOTSTRAP_PASSWORD"]
            process = subprocess.Popen(["dotnet", binary, "--urls", base], env=env, stdout=subprocess.DEVNULL)
            try:
                for _ in range(100):
                    try:
                        api_request(base, "identity/me", expected=401)
                        break
                    except urllib.error.URLError:
                        time.sleep(0.1)
                else:
                    raise RuntimeError("API did not start")
                login = api_request(base, "identity/login", "POST", {"username": "smtp-admin", "password": admin_password})
                token = login["token"]
                actor = api_request(base, "identity/me", token=token)["actorId"]
                account = api_request(base, "identity/users/" + actor, token=token)
                api_request(base, "email/recipients/" + actor, "PUT",
                    {"address": "admin@example.invalid", "verified": True, "version": account["version"]}, token, 204)
                delivery_id = api_request(base, "email/test", "POST", token=token, expected=202)["id"]
                message = smtp.received.get(timeout=30)
                assert message["To"] == "admin@example.invalid"
                assert message["Subject"] == "AxonForge email test"
                for _ in range(50):
                    history = api_request(base, "email/deliveries/" + delivery_id, token=token)
                    if history["status"] == "sent":
                        break
                    time.sleep(0.2)
                else:
                    raise RuntimeError("SMTP accepted but status did not commit")
                assert history["updatedBy"] is None
                user = api_request(base, "identity/users", "POST",
                    {"username": "smtp-user", "displayName": "SMTP User", "password": admin_password, "roleId": account["roleId"]}, token, 201)
                api_request(base, "email/recipients/" + user["id"], "PUT",
                    {"address": "user@example.invalid", "verified": True, "version": user["version"]}, token, 204)
                receipt = api_request(base, "email/recovery/" + user["id"], "POST", token=token, expected=202)
                assert set(receipt) == {"id"}
                recovery = smtp.received.get(timeout=30)
                assert recovery["To"] == "user@example.invalid"
                secret = recovery.get_content().split("screen: ", 1)[1].splitlines()[0].strip()
                api_request(base, "identity/password/reset", "POST", {"token": secret, "newPassword": replacement}, expected=204)
                api_request(base, "identity/password/reset", "POST", {"token": secret, "newPassword": replacement}, expected=400)
                api_request(base, "identity/login", "POST", {"username": "smtp-user", "password": replacement})
                print("STARTTLS test and recovery messages delivered to fixture; status committed and reset token consumed once")
            finally:
                process.terminate()
                process.wait(timeout=10)
                smtp.shutdown()

if __name__ == "__main__":
    main()
