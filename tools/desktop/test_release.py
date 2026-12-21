import datetime as dt
import hashlib
import zipfile
import json
from pathlib import Path
import tempfile
import unittest
import release

def source_files(directory,target):
    source=directory/"files"
    source.mkdir()
    sums=[]
    for name in sorted(release.names(target)):
        if name=="SHA256SUMS":continue
        content=("fixture "+name).encode()
        (source/name).write_bytes(content)
        if name.startswith("axonforge-"):
            sums.append(hashlib.sha256(content).hexdigest()+"  "+name)
    (source/"SHA256SUMS").write_bytes(("\r\n".join(sums)+"\r\n").encode())
    return source

class SignedRelease(unittest.TestCase):
    def test_both_targets_reject_stale_or_incomplete_executable_checksums(self):
        for target in release.TARGETS:
            with self.subTest(target=target),tempfile.TemporaryDirectory() as temp:
                directory=Path(temp)
                source=source_files(directory,target)
                release.package(source,target,directory/"ok.zip")
                checksums=(source/"SHA256SUMS").read_bytes().splitlines()
                for i,rows in enumerate([checksums[:1],checksums[:1]*2,checksums+[b"extra"]]):
                    (source/"SHA256SUMS").write_bytes(b"\n".join(rows))
                    with self.assertRaises(ValueError):
                        release.package(source,target,directory/f"bad{i}.zip")
                (source/"SHA256SUMS").write_bytes(b"\n".join(checksums))
                next(source.glob("axonforge-desktop-cli*")).write_bytes(b"changed after checksum")
                tampered=directory/"stale.zip"
                with zipfile.ZipFile(tampered,"x") as z:
                    for item in source.iterdir():z.write(item,item.name)
                with self.assertRaises(ValueError):
                    release.inspect_zip(tampered.read_bytes(),target)

    def test_detached_signature_requires_pinned_key_and_exact_package(self):
        with tempfile.TemporaryDirectory() as temp:
            directory=Path(temp)
            private=directory/"external.pem"
            public=directory/"pin.pem"
            release.command("genpkey","-algorithm","EC","-pkeyopt","ec_paramgen_curve:P-256","-out",private)
            public.write_bytes(release.command("pkey","-in",private,"-pubout"))
            target=release.local_target()
            package=directory/"pkg.zip"
            release.package(source_files(directory,target),target,package)
            expires=(dt.datetime.now(dt.timezone.utc)+dt.timedelta(hours=1)).isoformat()
            payload=directory/"unsigned.json"
            payload.write_bytes(release.prepare(package,target,"1.0",3,expires))
            signature=directory/"external.der"
            signature.write_bytes(release.command("dgst","-sha256","-sign",private,data=payload.read_bytes()))
            private.unlink()
            manifest=directory/"verified.json"
            changed=directory/"changed.zip"
            changed.write_bytes(package.read_bytes()+b"changed")
            with self.assertRaises(ValueError):
                release.attach(changed,target,payload,signature,public,manifest)
            self.assertFalse(manifest.exists())
            other=directory/"other.pem"
            other.write_bytes(release.command("pkey","-pubout",data=release.command("genpkey","-algorithm","EC","-pkeyopt","ec_paramgen_curve:P-256")))
            with self.assertRaises(ValueError):
                release.attach(package,target,payload,signature,other,manifest)
            self.assertFalse(manifest.exists())
            release.attach(package,target,payload,signature,public,manifest)
            self.assertEqual(release.verify(package,manifest,public,target,3)[0]["releaseSequence"],3)

    def test_install_and_rollback_gates(self):
        with tempfile.TemporaryDirectory() as temp:
            directory=Path(temp)
            private=directory/"private.pem";public=directory/"public.pem"
            release.command("genpkey","-algorithm","EC","-pkeyopt","ec_paramgen_curve:P-256","-out",private)
            public.write_bytes(release.command("pkey","-in",private,"-pubout"))
            target=release.local_target()
            source=source_files(directory,target)
            package=directory/"pkg.zip";manifest=directory/"manifest.json"
            release.package(source,target,package)
            expires=(dt.datetime.now(dt.timezone.utc)+dt.timedelta(hours=1)).isoformat()
            release.sign(package,target,"1.0.0",1,expires,private,manifest)
            result,_=release.verify(package,manifest,public,target,1)
            self.assertEqual(result["releaseSequence"],1)
            with self.assertRaises(ValueError):release.verify(package,manifest,public,target,2)
            with self.assertRaises(ValueError):release.verify(package,manifest,public,"windows-x86_64" if target.startswith("linux") else "linux-x86_64",1)
            root=directory/"install"
            release.install(package,manifest,public,1,root)
            self.assertEqual(json.loads((root/"current.json").read_text())["releaseSequence"],1)
            with self.assertRaises(ValueError):release.install(package,manifest,public,1,root)
            tampered=directory/"tampered.zip";tampered.write_bytes(package.read_bytes()+b"x")
            with self.assertRaises(ValueError):release.verify(tampered,manifest,public,target,1)
            update=directory/"next.json"
            release.sign(package,target,"1.0.0",2,expires,private,update)
            pointer=root/"current.json"
            saved=pointer.read_bytes()
            for invalid in (b"{}",b"null",b'{"releaseSequence":1,"releaseSequence":0}'):
                pointer.write_bytes(invalid)
                with self.assertRaises(ValueError):release.install(package,update,public,1,root)
            pointer.unlink()
            with self.assertRaises(ValueError):release.install(package,update,public,1,root)
            pointer.write_bytes(saved)
            release.install(package,update,public,1,root)
            self.assertEqual(json.loads((root/"current.json").read_text())["releaseSequence"],2)
            with self.assertRaises(ValueError):release.install(package,manifest,public,1,root)

if __name__=="__main__":unittest.main()
