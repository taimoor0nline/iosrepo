import datetime as dt
import json
from pathlib import Path
import tempfile
import unittest
import release

class SignedRelease(unittest.TestCase):
    def test_install_and_rollback_gates(self):
        with tempfile.TemporaryDirectory() as temp:
            directory=Path(temp)
            private=directory/"private.pem";public=directory/"public.pem"
            release.command("genpkey","-algorithm","EC","-pkeyopt","ec_paramgen_curve:P-256","-out",private)
            public.write_bytes(release.command("pkey","-in",private,"-pubout"))
            target=release.local_target()
            source=directory/"files";source.mkdir()
            for name in release.names(target):(source/name).write_bytes(("fixture "+name).encode())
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
            release.install(package,update,public,1,root)
            self.assertEqual(json.loads((root/"current.json").read_text())["releaseSequence"],2)
            with self.assertRaises(ValueError):release.install(package,manifest,public,1,root)

if __name__=="__main__":unittest.main()
