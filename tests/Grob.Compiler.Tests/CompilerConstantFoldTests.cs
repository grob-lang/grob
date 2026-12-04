using Grob.Core;

using Xunit;

using GrobCompiler = Grob.Compiler.Compiler;

namespace Grob.Compiler.Tests;

/// <summary>
/// The value a folded <c>const</c> inlines (D-473). The folder widens an <c>int</c> operand
/// beside a <c>float</c> one, as the operators do at run time, so a mixed constant folds to
/// the value the same expression has at run time rather than stopping the compiler, and
/// <c>==</c> compares by IEEE 754 as the <c>Equal</c> opcode does.
/// </summary>
public sealed class CompilerConstantFoldTests {
    private static GrobValue FoldedValueOf(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source + "\nprint(x)\n", bag);
        Ast.CompilationUnit unit = Parser.Parse(tokens, bag);
        new TypeChecker(bag, SharedCatalogue.Stdlib).Check(unit);
        Assert.False(bag.HasErrors, string.Join("; ", bag.Errors.Select(d => $"[{d.Code}] {d.Message}")));
        Chunk chunk = GrobCompiler.Compile(unit, bag);
        // The const emits no binding: `print(x)` is the whole program, a direct load of the
        // folded value from the pool, on the print's own line.
        int printLine = source.Count(c => c == '\n') + 2;
        Assert.Equal(1, chunk.ConstantCount);
        Assert.Equal(
            [(byte)OpCode.Constant, 0, (byte)OpCode.Print, (byte)OpCode.Return],
            Enumerable.Range(0, chunk.Count).Select(chunk.ReadByte));
        Assert.Equal([printLine, printLine, printLine], Enumerable.Range(0, 3).Select(chunk.GetLine));
        return chunk.ReadConstant(0);
    }

    [Theory]
    [InlineData("const x := 1 + 2.5", 3.5)]
    [InlineData("const x := 2.5 + 1", 3.5)]
    [InlineData("const x := 1 - 0.5", 0.5)]
    [InlineData("const x := 1.5 * 2", 3.0)]
    [InlineData("const x := 7 / 2.0", 3.5)]
    [InlineData("const x := 7 % 2.0", 1.0)]
    [InlineData("const x := -2.5", -2.5)]
    [InlineData("const f: float := 1\nconst x := f / 4", 0.25)]
    public void MixedNumericFold_WidensTheInt(string source, double expected) {
        GrobValue value = FoldedValueOf(source);
        Assert.True(value.IsFloat, value.ToString());
        Assert.Equal(expected, value.AsFloat());
    }

    [Theory]
    [InlineData("const x := 1 == 1.0", true)]
    [InlineData("const x := 1 != 1.0", false)]
    [InlineData("const x := 1 < 2.5", true)]
    [InlineData("const x := 2.5 <= 2", false)]
    [InlineData("const x := 3 > 2.5", true)]
    [InlineData("const x := 2.0 >= 2", true)]
    [InlineData("const x := 0.0 == -0.0", true)]
    [InlineData("const x := \"a\" < \"b\"", true)]
    [InlineData("const x := true && !false", true)]
    [InlineData("const x := false || false", false)]
    [InlineData("const x := nil == nil", true)]
    [InlineData("const z := 0\nconst x := z != 0 && 10 / z > 1", false)]
    [InlineData("const x := true || 1 / 0 > 0", true)]
    public void BoolFold_MatchesRuntime(string source, bool expected) {
        GrobValue value = FoldedValueOf(source);
        Assert.True(value.IsBool, value.ToString());
        Assert.Equal(expected, value.AsBool());
    }

    [Theory]
    [InlineData("const x := 7 / 2", 3L)]
    [InlineData("const x := -7 % 3", -1L)]
    [InlineData("const x := -9223372036854775807 - 1", long.MinValue)]
    [InlineData("const a := 6\nconst x := a * 7", 42L)]
    public void IntFold_IsUnchanged(string source, long expected) {
        GrobValue value = FoldedValueOf(source);
        Assert.True(value.IsInt, value.ToString());
        Assert.Equal(expected, value.AsInt());
    }
}
