using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// End-to-end tests for <c>?.</c> property access on a nullable primitive receiver
/// (<c>s?.length</c>): a nil receiver short-circuits to <c>nil</c> (D-403) and a non-nil
/// one reads the property through the guarded primitive rewrite (D-470, closing R-66).
/// </summary>
public sealed class OptionalChainPropertyAccessRuntimeTests {
    private static string NL => Environment.NewLine;

    private static (string Stdout, string Stderr, int ExitCode) RunSource(string source) {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.grob");
        File.WriteAllText(path, source);
        try {
            var stdout = new StringWriter(new StringBuilder());
            var stderr = new StringWriter(new StringBuilder());
            int exitCode = new RunCommand(stdout, stderr).Run(path);
            return (stdout.ToString(), stderr.ToString(), exitCode);
        } finally {
            File.Delete(path);
        }
    }

    private static string RunAndAssertSuccess(string source) {
        (string stdout, string stderr, int exitCode) = RunSource(source);
        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        return stdout;
    }

    [Fact]
    public void NilStringReceiver_PropertyAccess_ShortCircuitsToNil() {
        // Load-bearing: the primitive rewrite is kept for a nullable receiver (D-470)
        // and VisitMemberAccess wraps it in the IsNil guard. Without the guard a nil
        // receiver would go straight into 'string.length'.
        string stdout = RunAndAssertSuccess(
            "s: string? := nil\n" +
            "print(s?.length)\n");

        Assert.Equal($"nil{NL}", stdout);
    }

    [Fact]
    public void NonNilStringReceiver_PropertyAccess_ReturnsLength() {
        // R-66: this faulted the VM with "opcode GetProperty 'length' on receiver of
        // kind String not yet implemented" before D-470.
        string stdout = RunAndAssertSuccess(
            "s: string? := \"abcd\"\n" +
            "print(s?.length)\n");

        Assert.Equal($"4{NL}", stdout);
    }

    [Fact]
    public void NonNilStringReceiver_PropertyAccess_UnwrapsWithCoalesce() {
        string stdout = RunAndAssertSuccess(
            "s: string? := \"abc\"\n" +
            "t: string? := nil\n" +
            "print((s?.length ?? 0) + (t?.length ?? 100))\n");

        Assert.Equal($"103{NL}", stdout);
    }

    [Fact]
    public void NilStructReceiver_FieldAccess_ShortCircuitsToNil() {
        string stdout = RunAndAssertSuccess(
            "type Point {\n" +
            "    x: int\n" +
            "    y: int\n" +
            "}\n" +
            "p: Point? := nil\n" +
            "print(p?.x)\n");

        Assert.Equal($"nil{NL}", stdout);
    }
}
