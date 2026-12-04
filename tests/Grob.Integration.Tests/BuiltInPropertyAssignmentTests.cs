using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// An assignment to a property of a built-in type is refused at compile time with E0204 (R-104,
/// D-469), where <c>xs.length = 2</c> on an array and <c>s.length = 2</c> on a string once
/// type-checked and stopped the VM with an internal error. D-440 had refused only a named
/// type's property.
/// </summary>
public sealed class BuiltInPropertyAssignmentTests {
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

    private static void AssertRefused(string source, int line, int column) {
        (string stdout, string stderr, int exitCode) = RunSource(source);

        Assert.Equal(string.Empty, stdout);
        Assert.Equal(ExitCodes.CompileError, exitCode);
        Assert.StartsWith("error[E0204]", FirstLine(stderr), StringComparison.Ordinal);
        // No digit may follow the column, so ':2:1' does not accept ':2:10'.
        Assert.Matches($":{line}:{column}(?!\\d)", stderr);
        Assert.DoesNotContain("E9001", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void Reproducer_ArrayLengthAssigned_IsRefusedAtCompileTime() =>
        AssertRefused("""
            xs: int[] := [1]
            xs.length = 2
            """, 2, 1);

    [Fact]
    public void Reproducer_StringLengthAssigned_IsRefusedAtCompileTime() =>
        AssertRefused("""
            s := "abc"
            s.length = 2
            """, 2, 1);

    [Fact]
    public void Reproducer_MapLengthAssigned_IsRefusedAtCompileTime() =>
        AssertRefused("""
            m: map<string, int> := map<string, int>{ "a": 1 }
            m.length = 2
            """, 2, 1);

    [Fact]
    public void Reproducer_ArrayLengthIncremented_IsRefusedAtCompileTime() =>
        AssertRefused("""
            xs: int[] := [1]
            xs.length++
            """, 2, 1);

    [Fact]
    public void ReadingTheSameProperties_StillRuns() {
        (string stdout, string stderr, int exitCode) = RunSource("""
            xs: int[] := [1, 2]
            s := "abc"
            m: map<string, int> := map<string, int>{ "a": 1 }
            print(xs.length)
            print(s.length)
            print(m.length)
            """);

        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal("2\n3\n1", stdout.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'));
    }
}
