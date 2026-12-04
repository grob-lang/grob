using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>
/// The checker folds each <c>const</c> and reports a fold that faults as E0207 (R-68, D-473):
/// integer overflow, integer or float division or modulo by zero. Before D-473 the compiler's
/// folder met these first and stopped with an internal error, and a float divisor of zero
/// folded to Infinity or NaN where the same operation at run time raises E5004 or E5005.
/// </summary>
public sealed class TypeCheckerConstantFoldTests {
    private const string MinInt = "-9223372036854775807 - 1";

    private static DiagnosticBag TypeCheckSource(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source, bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        TypeChecker checker = new(bag, SharedCatalogue.Stdlib);
        checker.Check(unit);
        return bag;
    }

    private static void AssertFoldFault(DiagnosticBag bag, string fault, int line, int column) {
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0207", d.Code);
        Assert.Contains(fault, d.Message, StringComparison.Ordinal);
        Assert.Equal(line, d.Range.Start.Line);
        Assert.Equal(column, d.Range.Start.Column);
    }

    // -----------------------------------------------------------------------
    // Integer faults
    // -----------------------------------------------------------------------

    [Fact]
    public void IntDivision_ByZero_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x := 1 / 0\n"), "integer division by zero", line: 1, column: 12);

    [Fact]
    public void IntModulo_ByZero_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x := 1 % 0\n"), "integer modulo by zero", line: 1, column: 12);

    [Fact]
    public void IntDivision_MinByMinusOne_IsE0207Overflow() =>
        AssertFoldFault(TypeCheckSource($"const m := {MinInt}\nconst x := m / -1\n"), "integer overflow", line: 2, column: 12);

    [Fact]
    public void IntModulo_MinByMinusOne_IsE0207Overflow() =>
        AssertFoldFault(TypeCheckSource($"const m := {MinInt}\nconst x := m % -1\n"), "integer overflow", line: 2, column: 12);

    [Fact]
    public void IntAddition_PastMax_IsE0207Overflow() =>
        AssertFoldFault(TypeCheckSource("const x := 9223372036854775807 + 1\n"), "integer overflow", line: 1, column: 12);

    [Fact]
    public void IntSubtraction_PastMin_IsE0207Overflow() =>
        AssertFoldFault(TypeCheckSource($"const x := {MinInt} - 1\n"), "integer overflow", line: 1, column: 12);

    [Fact]
    public void IntMultiplication_PastMax_IsE0207Overflow() =>
        AssertFoldFault(TypeCheckSource("const x := 9223372036854775807 * 2\n"), "integer overflow", line: 1, column: 12);

    [Fact]
    public void IntNegation_OfMin_IsE0207Overflow() =>
        AssertFoldFault(TypeCheckSource($"const m := {MinInt}\nconst x := -m\n"), "integer overflow", line: 2, column: 12);

    // -----------------------------------------------------------------------
    // Float faults (D-273: a float divisor of zero raises at run time, so it may
    // not fold to Infinity or NaN)
    // -----------------------------------------------------------------------

    [Fact]
    public void FloatDivision_ByZero_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x := 1.0 / 0.0\n"), "float division by zero", line: 1, column: 12);

    [Fact]
    public void FloatDivision_ByNegativeZero_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x := 1.0 / -0.0\n"), "float division by zero", line: 1, column: 12);

    [Fact]
    public void FloatDivision_ZeroByZero_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x := 0.0 / 0.0\n"), "float division by zero", line: 1, column: 12);

    [Fact]
    public void FloatModulo_ByZero_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x := 1.0 % 0.0\n"), "float modulo by zero", line: 1, column: 12);

    // -----------------------------------------------------------------------
    // Where the fault is reported, and what it does to dependants
    // -----------------------------------------------------------------------

    [Fact]
    public void Fault_InNestedOperand_IsReportedAtTheFaultingSubExpression() =>
        AssertFoldFault(TypeCheckSource("const x := 2 + (1 / 0)\n"), "integer division by zero", line: 1, column: 17);

    [Fact]
    public void Fault_UnderUnaryOperator_IsReportedAtTheInnerOperation() =>
        AssertFoldFault(TypeCheckSource("const x := -(1 / 0)\n"), "integer division by zero", line: 1, column: 14);

    [Fact]
    public void Fault_ThroughReferencedConst_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const z := 0\nconst x := 10 / z\n"), "integer division by zero", line: 2, column: 12);

    [Fact]
    public void Fault_InAnnotatedConst_IsE0207() =>
        AssertFoldFault(TypeCheckSource("const x: int := 1 / 0\n"), "integer division by zero", line: 1, column: 17);

    [Fact]
    public void Fault_NamesTheConst() {
        Diagnostic d = Assert.Single(TypeCheckSource("const ratio := 1 / 0\n").Errors);
        Assert.Contains("'const ratio'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Fault_DependentConst_IsNotReportedAgain() =>
        AssertFoldFault(TypeCheckSource("const a := 1 / 0\nconst b := a + 1\nprint(b)\n"),
            "integer division by zero", line: 1, column: 12);

    [Fact]
    public void Faults_InTwoConsts_AreBothReported() {
        DiagnosticBag bag = TypeCheckSource("const a := 1 / 0\nconst b := 1 % 0\n");
        Assert.Equal(2, bag.Errors.Count());
        Assert.All(bag.Errors, d => Assert.Equal("E0207", d.Code));
    }

    // -----------------------------------------------------------------------
    // Folds that do not fault
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("const x := 7 / 2\n")]
    [InlineData("const x := 7 % -2\n")]
    [InlineData("const x := 7.0 / 2.0\n")]
    [InlineData("const x := 7.5 % 2.0\n")]
    [InlineData("const x := 0 / 5\n")]
    [InlineData("const x := " + MinInt + "\n")]
    [InlineData("const x := 9223372036854775807 + 0\n")]
    [InlineData("const m := " + MinInt + "\nconst x := m / 1\n")]
    [InlineData("const x := \"a\" + \"b\"\n")]
    [InlineData("const x := 1 < 2 && !(3 >= 4)\n")]
    public void Fold_WithoutFault_HasNoError(string source) {
        DiagnosticBag bag = TypeCheckSource(source);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // A constant whose operands carry a type error does not fold, and reports the type error
    // alone: the folder leaves an operand pair it cannot evaluate unresolved, never a fault.
    [Theory]
    [InlineData("const x := \"a\" - 1\n", "E0002")]
    [InlineData("const x := \"a\" * \"b\"\n", "E0002")]
    [InlineData("const x := \"a\" / 2\n", "E0002")]
    [InlineData("const x := \"a\" % \"b\"\n", "E0002")]
    [InlineData("const x := true < false\n", "E0002")]
    [InlineData("const x := 1 && true\n", "E0002")]
    [InlineData("const x := true || 1\n", "E0002")]
    [InlineData("const x := -\"a\"\n", "E0002")]
    [InlineData("const x := !1\n", "E0002")]
    [InlineData("const x := -true + 1\n", "E0002")]
    public void TypeErrorInConstant_IsTheOnlyDiagnostic(string source, string code) {
        DiagnosticBag bag = TypeCheckSource(source);
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal(code, d.Code);
        Assert.Equal(1, d.Range.Start.Line);
    }

    // Two causes, two diagnostics: the inner division faults, and the outer `+` mixes kinds.
    [Fact]
    public void FaultBesideTypeError_ReportsBoth() {
        DiagnosticBag bag = TypeCheckSource("const x := (1 / 0) + \"a\"\n");
        Assert.Equal(["E0002", "E0207"], bag.Errors.Select(d => d.Code));
        Assert.Equal([12, 13], bag.Errors.Select(d => d.Range.Start.Column));
    }

    [Fact]
    public void ParseErrorInConstant_IsNotAlsoE0207() {
        DiagnosticBag bag = TypeCheckSource("const x := 1 / \n");
        Assert.NotEmpty(bag.Errors);
        Assert.Equal("E2001", bag.Errors.First().Code);
        Assert.DoesNotContain(bag.Errors, d => d.Code == "E0207");
    }

    [Fact]
    public void NonConstBinding_DivisionByZero_IsLeftToTheRuntime() {
        DiagnosticBag bag = TypeCheckSource("x := 1 / 0\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Fact]
    public void NonConstantForm_IsE0205Only() {
        DiagnosticBag bag = TypeCheckSource("y := 0\nconst x := 1 / y\n");
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0205", d.Code);
    }
}
