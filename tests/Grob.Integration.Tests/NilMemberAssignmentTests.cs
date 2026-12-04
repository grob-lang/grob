using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// Assigning a member of <c>nil</c> is a runtime error as reading one is (R-84, D-469): E5201,
/// a <c>NilError</c> a script can catch. Before D-469 the VM's <c>SetProperty</c> met the nil
/// receiver as a broken invariant and stopped with an internal error.
/// </summary>
public sealed class NilMemberAssignmentTests {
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

    private static string FirstLine(string stderr) =>
        stderr.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')[0];

    [Fact]
    public void NilMemberAssignment_RaisesE5201() {
        (string stdout, string stderr, int exitCode) = RunSource("""
            c := nil
            c.x = 5
            """);

        Assert.Equal(string.Empty, stdout);
        Assert.Equal(ExitCodes.RuntimeError, exitCode);
        Assert.StartsWith("error[E5201]", FirstLine(stderr), StringComparison.Ordinal);
        // A runtime error reports the line only; no digit may follow it, so ':2' does not accept ':20'.
        Assert.Matches("\\.grob:2(?!\\d)", stderr);
        Assert.Contains("nil dereference", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("E9001", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void NilMemberRead_RaisesTheSameE5201AsAnAssignment() {
        (string stdout, string stderr, int exitCode) = RunSource("""
            c := nil
            print(c.x)
            """);

        Assert.Equal(string.Empty, stdout);
        Assert.Equal(ExitCodes.RuntimeError, exitCode);
        Assert.StartsWith("error[E5201]", FirstLine(stderr), StringComparison.Ordinal);
        Assert.Contains("cannot access member on nil value", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void NilMemberAssignment_InsideTry_IsCaughtAsNilError() {
        (string stdout, string stderr, int exitCode) = RunSource("""
            c := nil
            try {
                c.x = 5
            } catch (e: NilError) {
                print("caught")
            }
            print("after")
            """);

        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal("caught\nafter", stdout.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'));
    }
}
