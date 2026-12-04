using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// A <c>return</c>, <c>break</c> or <c>continue</c> that crosses a <c>finally</c> holding a
/// <c>try</c>/<c>finally</c> of its own compiles, and runs that nested <c>try</c> once on the
/// way out (R-81). Before the fix each stopped the compile with an internal error, E9001.
/// </summary>
public sealed class FinallyReplayNestedTryTests {
    private static (string Stdout, string Stderr, int ExitCode) RunSource(string source) {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.grob");
        File.WriteAllText(path, source);
        try {
            var stdout = new StringWriter(new StringBuilder());
            var stderr = new StringWriter(new StringBuilder());
            int exitCode = new RunCommand(stdout, stderr, new StringReader(string.Empty), verbose: false).Run(path);
            return (stdout.ToString(), stderr.ToString(), exitCode);
        } finally {
            File.Delete(path);
        }
    }

    private static string[] Lines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');

    private static void AssertPrints(string source, params string[] expected) {
        (string stdout, string stderr, int exitCode) = RunSource(source);

        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal(expected, Lines(stdout));
    }

    [Fact]
    public void Return_FinallyHoldsAnEmptyTryFinally_ReturnsTheValue() =>
        AssertPrints("""
            fn g(): int {
                try {
                    return 6
                } finally {
                    try {
                    } finally {
                    }
                }
            }
            print(g())
            """, "6");

    [Fact]
    public void Return_FinallyHoldsTryFinally_RunsTheNestedTryOnceThenReturns() =>
        AssertPrints("""
            fn g(): int {
                try {
                    return 6
                } finally {
                    try {
                        print("body")
                    } finally {
                        print("inner finally")
                    }
                }
            }
            print(g())
            """, "body", "inner finally", "6");

    [Fact]
    public void Return_CrossesTwoFinalliesEachHoldingTryFinally_RunsInnerThenOuter() =>
        AssertPrints("""
            fn g(): int {
                try {
                    try {
                        return 6
                    } finally {
                        try {
                            print("a")
                        } finally {
                            print("b")
                        }
                    }
                } finally {
                    try {
                        print("c")
                    } finally {
                        print("d")
                    }
                }
            }
            print(g())
            """, "a", "b", "c", "d", "6");

    [Fact]
    public void Return_NestedTryInTheFinallyCatchesItsOwnThrow_ReturnValueSurvives() =>
        AssertPrints("""
            fn g(): int {
                n := 10
                try {
                    return n + 1
                } finally {
                    try {
                        m := 99
                        throw RuntimeError { message: "inner" }
                    } catch e {
                        print("caught ${e.message}")
                    } finally {
                        print("inner finally")
                    }
                }
            }
            print(g())
            """, "caught inner", "inner finally", "11");

    [Fact]
    public void Break_FinallyHoldsTryFinally_RunsTheNestedTryOnceThenLeavesTheLoop() =>
        AssertPrints("""
            for i in 1..3 {
                try {
                    break
                } finally {
                    try {
                        print("body ${i}")
                    } finally {
                        print("inner finally ${i}")
                    }
                }
            }
            print("after")
            """, "body 1", "inner finally 1", "after");

    [Fact]
    public void Continue_FinallyHoldsTryFinally_RunsTheNestedTryOnEveryPass() =>
        AssertPrints("""
            for i in 1..3 {
                try {
                    if (i == 2) {
                        continue
                    }
                    print("pass ${i}")
                } finally {
                    try {
                        print("body ${i}")
                    } finally {
                        print("inner finally ${i}")
                    }
                }
            }
            print("after")
            """,
            "pass 1", "body 1", "inner finally 1",
            "body 2", "inner finally 2",
            "pass 3", "body 3", "inner finally 3",
            "after");
}
