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
        self.npm_inventory = {"dependencies": {"example": {"version": "1.0.0"}}}
        project = "/repo/src/Robotics.Api/Robotics.Api.csproj"
        self.nuget = {"version": 1, "parameters": "--vulnerable --include-transitive",
                      "sources": ["https://api.nuget.org/v3/index.json"], "projects": [{"path": project}]}
        self.inventory = {"version": 1, "parameters": "--include-transitive", "projects":[{"path": project,
                          "frameworks":[{"framework":"net10.0", "topLevelPackages":[{"id":"Example", "resolvedVersion": "1.0.0"}]}]}]}

    def write(self, rust_exit="0", npm_candidate=None):
        def stamp(scope, candidate=None):
            return {"schemaVersion": 1, **(candidate or self.candidate), "scope": scope}
        archive(self.paths[0], {"candidate.json": stamp("rust"), **{scope+suffix: value for scope in ("engine","desktop")
                  for suffix, value in ((".json", self.rust), (".exit", rust_exit), (".stderr", ""))}})
        archive(self.paths[1], {"candidate.json": stamp("npm", npm_candidate), "npm-vulnerabilities.json": self.npm,
                               "npm.json": self.npm_inventory,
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
        self.nuget["projects"][0]["frameworks"] = [{"framework":"net10.0", "transitivePackages":[{"vulnerabilities":[{}]}]}]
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

    def test_ambiguous_or_incomplete_evidence_blocks(self):
        self.write()
        # Duplicate properties must not let a later zero hide the original finding.
        with zipfile.ZipFile(self.paths[1]) as z:
            files = {k: z.read(k) for k in z.namelist()}
        self.assertIn(b'"critical": 0', files["npm-vulnerabilities.json"])
        files["npm-vulnerabilities.json"] = files["npm-vulnerabilities.json"].replace(
            b'"critical": 0', b'"critical": 1, "critical": 0')
        archive(self.paths[1], files)
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")
        self.write()
        with zipfile.ZipFile(self.paths[1]) as z:
            files = {k: z.read(k) for k in z.namelist() if k != "npm.json"}
        archive(self.paths[1], files)
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")

    def test_scan_diagnostics_or_invalid_source_block(self):
        self.nuget["problems"] = [{"level": "Warning", "message": "Advisory source unavailable"}]
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")
        del self.nuget["problems"]
        self.nuget["sources"] = [""]
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")

    def test_invalid_json_numbers_and_boolean_schema_are_rejected(self):
        self.npm["other"] = float("nan")
        self.inventory["version"] = True
        self.write()
        checks = inspect(*self.paths, self.candidate)["checks"]
        self.assertEqual(checks["npm"]["state"], "missing-invalid-or-incomplete")
        self.assertEqual(checks["nuget"]["state"], "missing-invalid-or-incomplete")

    def test_incomplete_or_unresolved_inventories_are_rejected(self):
        self.npm_inventory["dependencies"]["example"]["version"] = True
        self.inventory["parameters"] = ""
        self.write()
        checks = inspect(*self.paths, self.candidate)["checks"]
        self.assertEqual(checks["npm"]["state"], "missing-invalid-or-incomplete")
        self.assertEqual(checks["nuget"]["state"], "missing-invalid-or-incomplete")
        self.inventory["parameters"] = "--include-transitive"
        self.inventory["projects"][0]["frameworks"][0]["transitivePackages"] = [{"id": "MissingVersion"}]
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["checks"]["nuget"]["state"],
                         "missing-invalid-or-incomplete")

    def test_npm_inventory_calculates_distinct_resolved_transitive_dependencies(self):
        linked = {"child": {"version": "2.0.0", "dependencies": {
            "optional-unsupported-platform": {}, "example": {"version": "1.0.0"}}}}
        self.npm_inventory["dependencies"]["example"]["dependencies"] = linked
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "clear-scan-only")
        self.npm["metadata"]["dependencies"]["total"] = 1
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")

    def test_missing_or_broken_nested_packages_cannot_pass(self):
        for dependencies in ([], {"x": {"missing": True}}, {"x": {"version": "2", "invalid": True}},
                             {"x": {"version": "2", "problems": ["unresolved"]}}, {"x": {"version": 2}}):
            with self.subTest(dependencies=dependencies):
                self.npm_inventory["dependencies"]["example"]["dependencies"] = dependencies
                self.write()
                self.assertEqual(inspect(*self.paths, self.candidate)["checks"]["npm"]["state"],
                                 "missing-invalid-or-incomplete")

    def test_malformed_or_inconclusive_nuget_frameworks_cannot_pass(self):
        for frameworks in ({}, "", [{"framework": "net10.0", "problems": ["failed"]}],
                           [{"framework": "net10.0", "transitivePackages": {}}],
                           [{"framework": "net10.0", "topLevelPackages": ""}]):
            with self.subTest(frameworks=frameworks):
                self.nuget["projects"][0]["frameworks"] = frameworks
                self.write()
                self.assertEqual(inspect(*self.paths, self.candidate)["checks"]["nuget"]["state"],
                                 "missing-invalid-or-incomplete")

    def test_filtered_nuget_reports_cannot_substitute_for_complete_inventory_or_scan(self):
        for report, extra in ((self.inventory, "--outdated"), (self.inventory, "--deprecated"),
                              (self.inventory, "--vulnerable"), (self.nuget, "--framework net8.0")):
            original = report["parameters"]
            report["parameters"] = extra + " " + original
            self.write()
            with self.subTest(extra=extra):
                self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")
            report["parameters"] = original

    def test_nuget_framework_names_must_be_unique_and_match_the_inventory(self):
        inventory = self.inventory["projects"][0]["frameworks"]
        scan = self.nuget["projects"][0]
        for frameworks in ([{}], [{"framework": "net8.0"}], [{"framework": "net10.0"}] * 2):
            scan["frameworks"] = frameworks
            self.write()
            with self.subTest(frameworks=frameworks):
                self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")
        del scan["frameworks"]  # A clean dotnet vulnerability report omits this section.
        inventory.append(inventory[0])
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")

    def test_rust_scan_with_errors_and_non_array_warnings_block(self):
        self.rust["error"] = "Unavailable"
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")
        del self.rust["error"]
        self.rust["settings"]["informational_warnings"] = {"unmaintained": False, "unsound": False, "notice": False}
        self.write()
        self.assertEqual(inspect(*self.paths, self.candidate)["dependencyScanGate"], "blocked")
