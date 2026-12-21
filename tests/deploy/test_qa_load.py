"""Pure checks of the local load report. No network or database required."""
import unittest

import qa_load


class ReportingTests(unittest.TestCase):
    def test_slow_cohort_is_not_hidden_by_aggregate(self):
        data = [("assets", "A", 10.0)] * 99 + [("pilot-evidence", "B", 1500.01)]
        summary = qa_load.summarize(data)
        self.assertEqual(10, summary["latencyMs"]["p95"])
        self.assertEqual(1500.01, summary["byOperationAndTenant"]["pilot-evidence:B"]["latencyMs"]["p95"])
        self.assertEqual(["pilot-evidence:B"], summary["overBudget"])
        self.assertFalse(summary["fixtureBudgetPassed"])

    def test_exact_thresholds_and_worst_case(self):
        self.assertTrue(qa_load.summarize([("fleet", "A", 1500)])["fixtureBudgetPassed"])
        samples = [("fleet", "A", 10)] * 99 + [("fleet", "A", 10000.001)]
        self.assertFalse(qa_load.summarize(samples)["fixtureBudgetPassed"])

    def test_incomplete_or_invalid_input_cannot_pass(self):
        for samples in [[], [("fleet", "A", float("nan"))], [("fleet", "B", -1)]]:
            with self.subTest(samples=samples), self.assertRaises(ValueError):
                qa_load.summarize(samples)

    def test_checks_are_present_even_with_optimized_python(self):
        with self.assertRaises(RuntimeError):
            qa_load.require(False, "Scope mismatch")


if __name__ == "__main__":
    unittest.main()
