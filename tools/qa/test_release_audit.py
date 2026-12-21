import json
from pathlib import Path
import tempfile
import unittest
import zipfile

from release_audit import inspect, candidate_identity


def archive(path, files):
    with zipfile.ZipFile(path, "w") as z:
        for name, value in files.items():
            z.writestr(name, json.dumps(value) if isinstance(value, dict) else value)


class AuditTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.candidate = candidate_identity("owner/repo", "a" * 40, "12345", "1")
        self.paths = [Path(self.directory.name) / (kind + ".zip") for kind in ("rust", "npm", "nuget")]
        self.rust = {"database": {"advisory-count": 5}, "lockfile": {"dependency-count": 2},
                     "settings": {"ignore": [], "target_arch": [], "target_os": [], "severity": None, "informational_warnings": ["unmaintained", "unsound", "notice"]},
                     "vulnerabilities": {"found": False, "count": 0, "list": []}, "warnings": {}}
        self.npm = {"auditReportVersion": 2, "vulnerabilities": {},
                    "metadata": {"dependencies": {"total": 2},
                                 "vulnerabilities": {k: 0 for k in ("info","low","moderate","high","critical","total")}}}
        project = "/repo/src/Robotics.Api/Robotics.Api.csproj"
        self.nuget = {"version": 1, "parameters": "--vulnerable --include-transitive",
                      "sources": ["https://api.nuget.org/v3/index.json"], "projects": [{"path": project}]}
        self.inventory = {"version": 1, "projects":[{"path": project, "frameworks":[{"topLevelPackages":[{"id":"Example"}]}]}]}

    def write(self, rust_exit="0", npm_candidate=None):
        def stamp(scope, candidate=None):
            return {"schemaVersion": 1, **(candidate or self.candidate), "scope": scope}
        archive(self.paths[0], {"candidate.json": stamp("rust"), **{scope+suffix: value for scope in ("engine","desktop")
                  for suffix, value in ((".json", self.rust), (".exit", rust_exit), (".stderr", ""))}})
        archive(self.paths[1], {"candidate.json": stamp("npm", npm_candidate), "npm-vulnerabilities.json": self.npm,
                               "npm-audit.exit":"0", "npm-vulnerabilities.stderr":""})
        archive(self.paths[2], {"candidate.json": stamp("nuget"), "nuget-vulnerabilities.json": self.nuget,
                               "nuget.json": self.inventory, "nuget-audit.exit":"0", "nuget-vulnerabilities.stderr":""})

    def test_clear_scan_does_not_authorize_release(self):
        self.write()
        report = inspect(*self.paths, self.candidate)
        self.assertEqual(report["dependencyScanGate"], "clear-scan-only")
        self.assertEqual(report["securityApproval"], "not-established")
        self.assertEqual(report["productionRelease"], "not-authorized-by-this-report")

    def test_vulnerability_and_warning_block(self):
        self.rust["vulnerabilities"] = {"found": True, "count": 1, "list": [{}]}
        self.rust["warnings"] = {"unmaintained": [{}]}
        self.write("1")
        report = inspect(*self.paths, self.candidate)
        self.assertEqual(report["dependencyScanGate"], "blocked")
        self.assertEqual(report["checks"]["rustEngine"]["findings"], 1)
        self.assertEqual(report["checks"]["rustDesktop"]["warnings"], 1)

    def test_excluded_scan_and_missing_archive_block(self):
        self.rust["settings"]["ignore"] = ["RUSTSEC-example"]
        self.write()
        self.paths[1].unlink()
        report = inspect(*self.paths, self.candidate)
        self.assertEqual(report["dependencyScanGate"], "blocked")
        self.assertEqual(report["checks"]["rustEngine"]["state"], "missing-invalid-or-incomplete")
        self.assertEqual(report["checks"]["npm"]["state"], "missing-invalid-or-incomplete")

    def test_inconsistent_npm_counts_and_vulnerable_nuget_block(self):
        self.npm["metadata"]["vulnerabilities"]["total"] = 2
        self.nuget["projects"][0]["frameworks"] = [{"transitivePackages":[{"vulnerabilities":[{}]}]}]
        self.write()
        report = inspect(*self.paths, self.candidate)
        self.assertEqual(report["dependencyScanGate"], "blocked")
        self.assertEqual(report["checks"]["nuget"]["findings"], 1)
        self.assertEqual(report["checks"]["npm"]["state"], "missing-invalid-or-incomplete")

    def test_mixed_candidate_or_attempt_block(self):
        for candidate in (
            {**self.candidate, "commit": "b" * 40},
            {**self.candidate, "workflowRunId": "67890"},
            {**self.candidate, "runAttempt": "2"},
            {**self.candidate, "repository": "other/repo"},
        ):
            self.write(npm_candidate=candidate)
            report = inspect(*self.paths, self.candidate)
            self.assertEqual(report["dependencyScanGate"], "blocked")
            self.assertEqual(report["checks"]["npm"]["state"], "missing-invalid-or-incomplete")

    def test_disabled_informational_warnings_block(self):
        self.rust["settings"]["informational_warnings"] = []
        self.write()
        report = inspect(*self.paths, self.candidate)
        self.assertEqual(report["dependencyScanGate"], "blocked")
        self.assertEqual(report["checks"]["rustEngine"]["state"], "missing-invalid-or-incomplete")
