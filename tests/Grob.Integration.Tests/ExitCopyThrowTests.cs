using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// A <c>throw</c> from the copy of a <c>finally</c> that a <c>return</c>, <c>break</c> or
/// <c>continue</c> runs leaves every <c>try</c> the exit has already left (R-114, D-472):
/// it does not reach that <c>try</c>'s own <c>catch</c>, does not run its <c>finally</c>
/// again and is caught, if at all, further out. D-275 makes a <c>throw</c> from a
/// <c>finally</c> replace the transfer in flight.
/// </summary>
public sealed class ExitCopyThrowTests {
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

    /// <summary>
    /// Asserts the program prints <paramref name="expected"/>, then ends with E5904 for an
    /// uncaught <c>RuntimeError</c> with <paramref name="message"/>, located at
    /// <paramref name="line"/>. A runtime diagnostic carries <c>file:line</c> only (D-322).
    /// </summary>
    private static void AssertUncaughtAfterPrinting(string source, string message, int line, params string[] expected) {
        (string stdout, string stderr, int exitCode) = RunSource(source);
        string[] errorLines = Lines(stderr);

        Assert.Equal(1, exitCode);
        Assert.Equal($"error[E5904]: RuntimeError: {message}", errorLines[0]);
        Assert.EndsWith($".grob:{line}", errorLines[1], StringComparison.Ordinal);
        Assert.Equal(expected, Lines(stdout));
    }

    [Fact]
    public void Return_FinallyThrows_SkipsItsOwnCatchAndRunsTheFinallyOnce() =>
        AssertPrints("""
            fn g(): int {
                try {
                    return 1
                } catch e {
                    print("catch ${e.message}")
                    return 2
                } finally {
                    print("finally")
                    throw RuntimeError { message: "x" }
                }
            }
            try {
                print(g())
            } catch e {
                print("outer ${e.message}")
            }
            """, "finally", "outer x");

    [Fact]
    public void Break_FinallyThrows_SkipsItsOwnCatchAndLeavesUncaught() =>
        AssertUncaughtAfterPrinting("""
            for i in 1..2 {
                try {
                    break
                } catch e {
                    print("loop catch ${e.message}")
                } finally {
                    print("loop finally")
                    throw RuntimeError { message: "y" }
                }
            }
            print("after")
            """, "y", 8, "loop finally");

    [Fact]
    public void Continue_FinallyThrows_SkipsItsOwnCatchAndLeavesUncaught() =>
        AssertUncaughtAfterPrinting("""
            for i in 1..2 {
                try {
                    continue
                } catch e {
                    print("loop catch ${e.message}")
                } finally {
                    print("loop finally ${i}")
                    throw RuntimeError { message: "z" }
                }
            }
            print("after")
            """, "z", 8, "loop finally 1");

    [Fact]
    public void Return_InnerFinallyThrows_TheOuterTryCatchesIt() =>
        AssertPrints("""
            fn g(): int {
                try {
                    try {
                        return 1
                    } finally {
                        print("inner finally")
                        throw RuntimeError { message: "inner" }
                    }
                } catch e {
                    print("outer caught ${e.message}")
                    return 2
                } finally {
                    print("outer finally")
                }
            }
            print(g())
            """, "inner finally", "outer caught inner", "outer finally", "2");

    [Fact]
    public void Return_CrossingCatchOnlyTry_OuterFinallysThrowSkipsThatCatch() =>
        AssertPrints("""
            fn g(): int {
                try {
                    try {
                        return 1
                    } catch e {
                        print("wrong catch ${e.message}")
                        return 3
                    }
                } finally {
                    print("finally")
                    throw RuntimeError { message: "x" }
                }
            }
            try {
                print(g())
            } catch e {
                print("outer ${e.message}")
            }
            """, "finally", "outer x");

    [Fact]
    public void Return_FinallyCallsAFunctionThatThrows_SkipsItsOwnCatch() =>
        AssertPrints("""
            fn boom(): void {
                throw RuntimeError { message: "x" }
            }
            fn g(): int {
                try {
                    return 1
                } catch e {
                    print("catch ${e.message}")
                    return 2
                } finally {
                    print("finally")
                    boom()
                }
            }
            try {
                print(g())
            } catch e {
                print("outer ${e.message}")
            }
            """, "finally", "outer x");

    [Fact]
    public void ReturnFromCatch_FinallyThrows_RunsTheFinallyOnce() =>
        AssertPrints("""
            fn g(): int {
                try {
                    throw RuntimeError { message: "first" }
                } catch e {
                    print("catch ${e.message}")
                    return 2
                } finally {
                    print("finally")
                    throw RuntimeError { message: "x" }
                }
            }
            try {
                print(g())
            } catch e {
                print("outer ${e.message}")
            }
            """, "catch first", "finally", "outer x");

    [Fact]
    public void Return_FinallysNestedTryThrows_SkipsTheOuterTrysCatch() =>
        AssertPrints("""
            fn g(): int {
                try {
                    return 6
                } catch e {
                    print("wrong catch ${e.message}")
                    return 0
                } finally {
                    try {
                        print("body")
                    } finally {
                        throw RuntimeError { message: "x" }
                    }
                }
            }
            try {
                print(g())
            } catch e {
                print("outer ${e.message}")
            }
            """, "body", "outer x");
}
