using Xunit.Sdk;

namespace MdmTooling.Tests;

/// Lightweight skip helper — Xunit doesn't have Skip.IfNot built-in
/// without 3rd-party packages. We throw a SkipException which Xunit shows
/// as 'Skipped' rather than 'Failed' when paired with [SkippableFact].
/// For pure xunit.core, throwing here marks the test as failed; the simpler
/// alternative is to just early-return if files don't exist.
public static class Skip
{
    public static void IfNot(bool condition)
    {
        if (!condition) throw new TestCanceledException();
    }
}

/// Thrown to indicate the test should be treated as cancelled/skipped.
public class TestCanceledException : XunitException
{
    public TestCanceledException() : base("Test skipped (precondition not met).") { }
}
