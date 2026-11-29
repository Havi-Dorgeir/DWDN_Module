using System;
using System.Collections.Generic;

namespace DWDN_MechanicsTester
{
    public enum TestStatus
    {
        Passed,
        Failed,
        Skipped
    }

    public class TestCaseResult
    {
        public string Name { get; set; } = "";
        public string SuiteName { get; set; } = "";
        public TestStatus Status { get; set; } = TestStatus.Passed;
        public string Message { get; set; } = "OK";
        public double DurationMs { get; set; }
        public string? StackTrace { get; set; }
    }

    public class TestSuiteResult
    {
        public string SuiteName { get; set; } = "";
        public string Description { get; set; } = "";
        public int Total => Results.Count;
        public int Passed => Results.FindAll(r => r.Status == TestStatus.Passed).Count;
        public int Failed => Results.FindAll(r => r.Status == TestStatus.Failed).Count;
        public double DurationMs { get; set; }
        public List<TestCaseResult> Results { get; set; } = new();
    }

    public class TestRunReport
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public int TotalSuites => Suites.Count;
        public int TotalTests { get; set; }
        public int TotalPassed { get; set; }
        public int TotalFailed { get; set; }
        public double TotalDurationMs { get; set; }
        public List<TestSuiteResult> Suites { get; set; } = new();
    }

    public class TestAssertionException : Exception
    {
        public TestAssertionException(string message) : base(message) { }
    }

    /// <summary>Thrown when a test cannot run in the current environment (e.g. no dedicated server installed).</summary>
    public class TestSkipException : Exception
    {
        public TestSkipException(string message) : base(message) { }
    }

    public static class Assert
    {
        public static void IsTrue(bool condition, string message)
        {
            if (!condition)
                throw new TestAssertionException($"[FAIL] Ожидалось True, получено False: {message}");
        }

        public static void IsFalse(bool condition, string message)
        {
            if (condition)
                throw new TestAssertionException($"[FAIL] Ожидалось False, получено True: {message}");
        }

        public static void AreEqual<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new TestAssertionException($"[FAIL] Несовпадение значений. Ожидалось: '{expected}', получено: '{actual}'. Причина: {message}");
        }

        public static void AreApproximatelyEqual(float expected, float actual, float tolerance, string message)
        {
            float diff = Math.Abs(expected - actual);
            if (diff > tolerance)
                throw new TestAssertionException($"[FAIL] Числовое расхождение ({diff:F4} > {tolerance:F4}). Ожидалось: {expected:F4}, получено: {actual:F4}. {message}");
        }

        public static void IsNotNull(object? obj, string message)
        {
            if (obj == null)
                throw new TestAssertionException($"[FAIL] Объект оказался null: {message}");
        }

        public static void IsNull(object? obj, string message)
        {
            if (obj != null)
                throw new TestAssertionException($"[FAIL] Объект оказался не-null ('{obj}'): {message}");
        }

        public static void Fail(string message)
        {
            throw new TestAssertionException($"[FAIL] {message}");
        }

        public static void Skip(string reason)
        {
            throw new TestSkipException($"[SKIP] {reason}");
        }
    }

    /// <summary>
    /// Shared single-execution template for all suites (stopwatch, Passed/Skipped/Failed mapping,
    /// result registration). Suite classes must delegate here instead of copying this logic.
    /// </summary>
    public static class TestRunner
    {
        public static void RunTest(TestSuiteResult suite, string testName, Action testAction)
        {
            var tc = new TestCaseResult { Name = testName, SuiteName = suite.SuiteName };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                testAction();
                tc.Status = TestStatus.Passed;
                tc.Message = "PASSED";
            }
            catch (TestSkipException skip)
            {
                tc.Status = TestStatus.Skipped;
                tc.Message = skip.Message;
            }
            catch (Exception ex)
            {
                tc.Status = TestStatus.Failed;
                tc.Message = ex.Message;
                tc.StackTrace = ex.StackTrace;
            }
            finally
            {
                sw.Stop();
                tc.DurationMs = sw.Elapsed.TotalMilliseconds;
                suite.Results.Add(tc);
            }
        }
    }
}
