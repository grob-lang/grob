using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// A member read, called or assigned on a function value is E1002 at compile time (R-67,
/// D-471), where <c>h.frobnicate(1)</c> once stopped the VM with 'opcode GetProperty
/// 'frobnicate' on receiver of kind Function not yet implemented'. The reported column is
/// the receiver's, as at every other E1002 site. A function value read through a function
/// type, a parameter, a field and a nullable still runs when no member is named.
/// </summary>
public sealed class FunctionValueMemberTests {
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

    private static void AssertNoMember(string source, string member, int line, int column) {
        (string stdout, string stderr, int exitCode) = RunSource(source);

        Assert.Equal(string.Empty, stdout);
        Assert.Equal(ExitCodes.CompileError, exitCode);
        Assert.StartsWith("error[E1002]", FirstLine(stderr), StringComparison.Ordinal);
        Assert.Contains($"has no member '{member}'", FirstLine(stderr), StringComparison.Ordinal);
        // No digit may follow the column, so ':3:6' does not accept ':3:60'.
        Assert.Matches($":{line}:{column}(?!\\d)", stderr);
        Assert.DoesNotContain("internal error", stderr, StringComparison.Ordinal);
        Assert.DoesNotContain("E9001", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public void MemberCallOnFunctionTypedBinding_IsE1002() =>
        AssertNoMember("""
            g: fn(int): int := (n: int) => n + 1
            h: fn(int): int := g
            x := h.frobnicate(1)
            """, "frobnicate", 3, 6);

    [Fact]
    public void PropertyReadOnFunctionTypedBinding_IsE1002() =>
        AssertNoMember("""
            g: fn(int): int := (n: int) => n + 1
            h: fn(int): int := g
            print(h.length)
            """, "length", 3, 7);

    [Fact]
    public void OptionalMemberCallOnNullableFunction_IsE1002() =>
        AssertNoMember("""
            g: fn(int): int := (n: int) => n + 1
            hn: (fn(int): int)? := g
            x := hn?.frobnicate(1)
            """, "frobnicate", 3, 6);

    [Fact]
    public void MemberCallOnFunctionField_IsE1002() =>
        AssertNoMember("""
            type Box {
                op: fn(int): int
            }
            bx := Box { op: (n: int) => n + 1 }
            x := bx.op.nope()
            """, "nope", 5, 6);

    [Fact]
    public void MemberAssignmentOnFunctionTypedBinding_IsE1002() =>
        AssertNoMember("""
            g: fn(int): int := (n: int) => n + 1
            h: fn(int): int := g
            h.x = 1
            """, "x", 3, 1);

    [Fact]
    public void FunctionValue_StillCalledAndPassed_Runs() {
        (string stdout, string stderr, int exitCode) = RunSource("""
            type Box {
                op: fn(int): int
            }
            g: fn(int): int := (n: int) => n + 1
            bx := Box { op: g }
            print(bx.op(2))
            print(g(3))
            """);

        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal("3\n4", stdout.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'));
    }
}
