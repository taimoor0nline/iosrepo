"""Offline, signed desktop distribution. No download, execution or hardware I/O."""
import argparse
import base64
import datetime as dt
import hashlib
import io
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import tempfile
import zipfile

MAX_PACKAGE = 128 * 1024 * 1024
SAFE = re.compile(r"[A-Za-z0-9._-]{1,64}\Z")
TARGETS = {"windows-x86_64", "linux-x86_64"}

def read(path, limit):
    path = Path(path)
    if path.is_symlink() or not path.is_file() or not 0 < path.stat().st_size <= limit:
        raise ValueError("Invalid bounded file")
    with path.open("rb") as stream:
        data = stream.read(limit + 1)
    if not 0 < len(data) <= limit:
        raise ValueError("File exceeds limit")
    return data

def names(target):
    if target not in TARGETS:
        raise ValueError("Unsupported desktop target")
    ext = ".exe" if target.startswith("windows") else ""
    return {"axonforge-desktop-agent" + ext, "axonforge-desktop-cli" + ext, "README.md", "Cargo.lock", "SHA256SUMS"}

def command(*args, data=None):
    try:
        return subprocess.run(["openssl", *map(str,args)], input=data, capture_output=True, check=True, timeout=20).stdout
    except (subprocess.SubprocessError, OSError) as e:
        raise ValueError("OpenSSL verification or signing failed") from e

def check_key(key):
    text = command("pkey", "-pubin", "-in", key, "-text", "-noout")
    if b"prime256v1" not in text and b"NIST CURVE: P-256" not in text:
        raise ValueError("Pinned release key must be P-256")

def raw_signature(der):
    # P-256 ECDSA DER SEQUENCE of two positive INTEGERs; sizes are bounded.
    if len(der) < 8 or der[0] != 0x30 or der[1] != len(der)-2:
        raise ValueError("Invalid signature format")
    offset=2
    parts=[]
    for _ in range(2):
        if der[offset] != 2:
            raise ValueError("Invalid signature integer")
        size=der[offset+1]
        value=der[offset+2:offset+2+size]
        offset += 2+size
        if not value or len(value)>33 or value[0]&0x80:
            raise ValueError("Invalid signature integer")
        if value[0]==0:
            value=value[1:]
        if len(value)>32:
            raise ValueError("Invalid signature integer")
        parts.append(value.rjust(32,b"\x00"))
    if offset!=len(der):
        raise ValueError("Invalid signature format")
    return b"".join(parts)

def der_signature(raw):
    if len(raw)!=64:
        raise ValueError("Invalid release signature")
    parts=[]
    for pos in (0,32):
        value=raw[pos:pos+32].lstrip(b"\x00") or b"\x00"
        if value[0]&0x80:
            value=b"\x00"+value
        parts.append(bytes([2,len(value)])+value)
    seq=b"".join(parts)
    return bytes([0x30,len(seq)])+seq

def package(folder, target, output):
    contents={name:read(Path(folder)/name,MAX_PACKAGE) for name in names(target)}
    if sum(map(len,contents.values()))>MAX_PACKAGE:
        raise ValueError("Package too large")
    with zipfile.ZipFile(output,"x",compression=zipfile.ZIP_DEFLATED) as archive:
        for name,data in sorted(contents.items()):
            archive.writestr(name,data)

def sign(archive, target, version, sequence, expires, key, output):
    data=read(archive,MAX_PACKAGE)
    manifest={"schemaVersion":1,"target":target,"version":version,"releaseSequence":sequence,
        "sizeBytes":len(data),"sha256":hashlib.sha256(data).hexdigest(),"expiresAt":expires}
    validate(manifest,data,target,1)
    inspect_zip(data,target)
    payload=json.dumps(manifest,separators=(",",":")).encode()
    with tempfile.TemporaryDirectory() as temp:
        pub=Path(temp)/"release.pem"
        pub.write_bytes(command("pkey","-in",key,"-passin","pass:","-pubout"))
        check_key(pub)
        signature=raw_signature(command("dgst","-sha256","-sign",key,"-passin","pass:",data=payload))
    with Path(output).open("x",encoding="utf-8") as out:
        json.dump({"payload":base64.b64encode(payload).decode(),"signature":base64.b64encode(signature).decode()},out)

def validate(m,data,target,floor):
    if set(m)!={"schemaVersion","target","version","releaseSequence","sizeBytes","sha256","expiresAt"} or (
        m["schemaVersion"]!=1 or target not in TARGETS or m["target"]!=target or
        not isinstance(m["version"],str) or not SAFE.fullmatch(m["version"]) or
        type(m["releaseSequence"]) is not int or not floor<=m["releaseSequence"]<=2**63-1 or floor<1 or
        type(m["sizeBytes"]) is not int or m["sizeBytes"]!=len(data) or
        m["sha256"]!=hashlib.sha256(data).hexdigest() or
        dt.datetime.fromisoformat(m["expiresAt"].replace("Z","+00:00"))<=dt.datetime.now(dt.timezone.utc)):
        raise ValueError("Manifest target, release floor, expiry or digest rejected")

def inspect_zip(data,target):
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        expected=names(target)
        entries=z.infolist()
        if len(entries)!=len(expected) or {e.filename for e in entries}!=expected or sum(e.file_size for e in entries)>MAX_PACKAGE:
            raise ValueError("Unexpected package entries")
        if any(e.is_dir() or not 0<e.file_size<=MAX_PACKAGE or e.flag_bits&1 or
               ((e.external_attr>>16)&0o170000) not in (0,0o100000) for e in entries):
            raise ValueError("Unsafe package entry")
        return {e.filename:z.read(e) for e in entries}

def verify(archive, envelope, public_key, target, floor):
    data=read(archive,MAX_PACKAGE)
    key=read(public_key,4096)
    wrapper=json.loads(read(envelope,8192))
    if set(wrapper)!={"payload","signature"}:
        raise ValueError("Unexpected envelope")
    payload=base64.b64decode(wrapper["payload"],validate=True)
    signature=der_signature(base64.b64decode(wrapper["signature"],validate=True))
    if len(payload)>4096:
        raise ValueError("Manifest too large")
    with tempfile.TemporaryDirectory() as temp:
        pin=Path(temp)/"pinned.pem"
        sig=Path(temp)/"manifest.sig"
        pin.write_bytes(key);sig.write_bytes(signature)
        check_key(pin)
        command("dgst","-sha256","-verify",pin,"-signature",sig,data=payload)
    manifest=json.loads(payload)
    validate(manifest,data,target,floor)
    return manifest,inspect_zip(data,target)

def local_target():
    name=platform.system().lower()
    if platform.machine().lower() not in ("amd64","x86_64") or name not in ("linux","windows"):
        raise ValueError("Unsupported local platform")
    return name+"-x86_64"

def install(archive,envelope,key,floor,root):
    root=Path(root).absolute()
    if root.is_symlink():
        raise ValueError("Installation root cannot be a symlink")
    root.mkdir(mode=0o700,parents=True,exist_ok=True)
    # The root belongs to the current managed user; never use shared writable directories.
    lock=root/".install.lock"
    fd=os.open(lock,os.O_CREAT|os.O_EXCL|os.O_WRONLY,0o600)
    os.close(fd)
    stage=None
    try:
        current=root/"current.json"
        saved=json.loads(read(current,8192)) if current.exists() else None
        if saved:
            floor=max(floor,int(saved["releaseSequence"]))
        manifest,contents=verify(archive,envelope,key,local_target(),floor)
        if saved and manifest["releaseSequence"]<=saved["releaseSequence"]:
            raise ValueError("Release sequence must advance; obtain a separately signed newer rollback package")
        dest=root/("release-"+str(manifest["releaseSequence"]))
        if dest.exists():
            raise ValueError("Release directory already exists; operator review required")
        stage=Path(tempfile.mkdtemp(prefix=".stage-",dir=root))
        for name,data in contents.items():
            path=stage/name
            path.write_bytes(data)
            if name.startswith("axonforge-desktop-"):
                path.chmod(0o700)
        stage.rename(dest)
        stage=None
        pointer=root/".current.tmp"
        with pointer.open("x",encoding="utf-8") as f:
            json.dump({**manifest,"directory":dest.name},f)
            f.flush();os.fsync(f.fileno())
        os.replace(pointer,current)
        return manifest
    finally:
        if stage is not None:
            shutil.rmtree(stage)
        lock.unlink()

def main():
    p=argparse.ArgumentParser()
    sub=p.add_subparsers(dest="action",required=True)
    pack=sub.add_parser("package")
    pack.add_argument("--input",required=True);pack.add_argument("--output",required=True)
    pack.add_argument("--target",choices=sorted(TARGETS),required=True)
    signing=sub.add_parser("sign")
    signing.add_argument("--package",required=True);signing.add_argument("--manifest",required=True)
    signing.add_argument("--target",choices=sorted(TARGETS),required=True)
    signing.add_argument("--version",required=True);signing.add_argument("--sequence",type=int,required=True)
    signing.add_argument("--expires",required=True);signing.add_argument("--private-key",required=True)
    for action in ("verify","install"):
        task=sub.add_parser(action)
        task.add_argument("--package",required=True);task.add_argument("--manifest",required=True)
        task.add_argument("--public-key",required=True);task.add_argument("--minimum-sequence",type=int,required=True)
        if action=="verify":
            task.add_argument("--target",choices=sorted(TARGETS),required=True)
        else:
            task.add_argument("--root",required=True)
    a=p.parse_args()
    try:
        if a.action=="package":package(a.input,a.target,a.output)
        elif a.action=="sign":sign(a.package,a.target,a.version,a.sequence,a.expires,a.private_key,a.manifest)
        elif a.action=="verify":print(json.dumps(verify(a.package,a.manifest,a.public_key,a.target,a.minimum_sequence)[0]))
        else:print(json.dumps(install(a.package,a.manifest,a.public_key,a.minimum_sequence,a.root)))
    except (ValueError,OSError,KeyError,TypeError,IndexError,zipfile.BadZipFile) as e:
        p.exit(1,"Release operation failed; check trusted inputs and managed installation state.\n")

if __name__=="__main__":
    main()
