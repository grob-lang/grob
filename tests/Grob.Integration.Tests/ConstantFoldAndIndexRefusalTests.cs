using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// The reproducers of R-68, R-75 and R-93, through the CLI (D-473). Each once stopped with an
/// internal error, E9001: a constant that overflowed or divided by zero in the compiler's
/// folding, an index on a value with no index, and an array index of a kind other than
/// <c>int</c>, in the VM. Each is now refused at compile time with a registered code.
/// </summary>
public sealed class ConstantFoldAndIndexRefusalTests {
    private const string MinInt = "-9223372036854775807 - 1";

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

    private static void AssertRefused(string source, string code, int line, int column) {
        (string stdout, string stderr, int exitCode) = RunSource(source);

        Assert.Equal(string.Empty, stdout);
        Assert.Equal(ExitCodes.CompileError, exitCode);
        Assert.StartsWith($"error[{code}]", stderr.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
        // No digit may follow the column, so ':2:1' does not accept ':2:10'.
        Assert.Matches($":{line}:{column}(?!\\d)", stderr);
        Assert.DoesNotContain("E9001", stderr, StringComparison.Ordinal);
    }

    // R-68: a constant whose fold faults.
    [Theory]
    [InlineData("const x := 1 / 0\nprint(x)\n", 1)]
    [InlineData("const x := 1 % 0\nprint(x)\n", 1)]
    [InlineData("const m := " + MinInt + "\nconst x := m / -1\nprint(x)\n", 2)]
    [InlineData("const m := " + MinInt + "\nconst x := m % -1\nprint(x)\n", 2)]
    [InlineData("const m := " + MinInt + "\nconst x := -m\nprint(x)\n", 2)]
    [InlineData("const x := 9223372036854775807 + 1\nprint(x)\n", 1)]
    [InlineData("const x := 1.0 / 0.0\nprint(x)\n", 1)]
    [InlineData("const x := 1.0 % 0.0\nprint(x)\n", 1)]
    public void Reproducer_ConstantFoldFault_IsE0207(string source, int line) =>
        AssertRefused(source, "E0207", line, 12);

    // A mixed constant folded to the value the same expression has at run time, where it once
    // stopped the compiler.
    [Fact]
    public void MixedNumericConstant_PrintsItsRuntimeValue() {
        (string stdout, string stderr, int exitCode) = RunSource(
            "const x := 1 + 2.5\nconst y := 1 == 1.0\nprint(x)\nprint(y)\n");

        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal("3.5\ntrue\n", stdout.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    // R-75: an index on a value with no index.
    [Theory]
    [InlineData("one := 1\nprint(one[0])\n", 2, 7)]
    [InlineData("b := true\nprint(b[0])\n", 2, 7)]
    [InlineData("arr := 1.5\nprint(arr[0])\n", 2, 7)]
    [InlineData("g := guid.newV4()\nprint(g[0])\n", 2, 7)]
    [InlineData("print(\"abc\"[0])\n", 1, 7)]
    [InlineData("one := 1\none[0] += one\n", 2, 1)]
    [InlineData("one := 1\none[0] = 2\n", 2, 1)]
    public void Reproducer_IndexOnValueWithNoIndex_IsE0018(string source, int line, int column) =>
        AssertRefused(source, "E0018", line, column);

    // R-93: an array index of a kind other than int.
    [Theory]
    [InlineData("names := [\"a\", \"b\"]\nprint(names[names])\n", "E0001")]
    [InlineData("names := [\"a\", \"b\"]\nprint(names[\"x\"])\n", "E0001")]
    [InlineData("names := [\"a\", \"b\"]\nprint(names[1.5])\n", "E0001")]
    [InlineData("names := [\"a\", \"b\"]\nprint(names[nil])\n", "E0001")]
    [InlineData("names := [\"a\", \"b\"]\ni: int? := nil\nprint(names[i])\n", "E0104")]
    public void Reproducer_ArrayIndexNotAnInt_IsRefusedAtTheIndex(string source, string code) {
        int line = source.Count(c => c == '\n');
        AssertRefused(source, code, line, 13);
    }

    // The nullable receiver: E5201 at run time before, E0101 at compile time now.
    [Fact]
    public void NullableArrayReceiver_IsE0101() =>
        AssertRefused("a: int[]? := nil\nprint(a[0])\n", "E0101", 2, 7);
}
