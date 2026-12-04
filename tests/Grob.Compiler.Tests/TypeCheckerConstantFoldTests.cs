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
        Assert.Equal("E0207", d.Code);
        Assert.Equal(1, d.Range.Start.Line);
        Assert.Equal(16, d.Range.Start.Column);
        Assert.Contains("'const ratio'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Fault_DependentConst_IsNotReportedAgain() =>
        AssertFoldFault(TypeCheckSource("const a := 1 / 0\nconst b := a + 1\nprint(b)\n"),
            "integer division by zero", line: 1, column: 12);

    // The reader of a faulted const does not fold, but a fault of its own beside that reader
    // is a second cause and is reported (PR #296 review).
    [Fact]
    public void IndependentFault_BesideAReaderOfAFaultedConst_IsReported() {
        DiagnosticBag bag = TypeCheckSource("const a := 1 / 0\nconst b := a + (2 / 0)\n");
        Assert.Equal(["E0207", "E0207"], bag.Errors.Select(d => d.Code));
        Assert.Equal([(1, 12), (2, 17)], bag.Errors.Select(d => (d.Range.Start.Line, d.Range.Start.Column)));
    }

    // Whether `&&` or `||` would evaluate its right operand is unknown when the left one did
    // not fold, so the right one is not folded.
    [Fact]
    public void FaultBesideAShortCircuitOfAFaultedConst_IsNotReported() =>
        AssertFoldFault(TypeCheckSource("const a := 1 / 0 > 0\nconst b := a && 1 / 0 > 0\n"),
            "integer division by zero", line: 1, column: 12);

    // A const refused for its annotation gives its readers no value, so a fold through it
    // reports nothing more (PR #296 review).
    [Fact]
    public void ReaderOfAConstRefusedForItsAnnotation_IsNotFolded() {
        DiagnosticBag bag = TypeCheckSource("const zero: string := 0\nconst x := 1 / zero\n");
        // The refused annotation is the only diagnostic: `1 / zero` adds no E0207.
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0001", d.Code);
        Assert.Equal((1, 23), (d.Range.Start.Line, d.Range.Start.Column));
    }

    // A const whose initialiser has a type error gives its readers no value either, so a
    // fault its value would expose in a reader is not reported (PR #296 review).
    [Fact]
    public void ReaderOfAConstWithATypeErrorInItsValue_IsNotFolded() {
        DiagnosticBag bag = TypeCheckSource("const gate := 1 == \"x\"\nconst x := gate || 1 / 0 > 0\n");
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0002", d.Code);
        Assert.Equal((1, 15), (d.Range.Start.Line, d.Range.Start.Column));
    }

    [Fact]
    public void Faults_InTwoConsts_AreBothReported() {
        DiagnosticBag bag = TypeCheckSource("const a := 1 / 0\nconst b := 1 % 0\n");
        Assert.Equal(["E0207", "E0207"], bag.Errors.Select(d => d.Code));
        Assert.Equal([(1, 12), (2, 12)], bag.Errors.Select(d => (d.Range.Start.Line, d.Range.Start.Column)));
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
    // A logical operator reports at the operand that is not a bool, the others at the expression.
    [InlineData("const x := \"a\" - 1\n", 12)]
    [InlineData("const x := \"a\" * \"b\"\n", 12)]
    [InlineData("const x := \"a\" / 2\n", 12)]
    [InlineData("const x := \"a\" % \"b\"\n", 12)]
    [InlineData("const x := true < false\n", 12)]
    [InlineData("const x := 1 && true\n", 12)]
    [InlineData("const x := false || 1\n", 21)]
    [InlineData("const x := -\"a\"\n", 12)]
    [InlineData("const x := !1\n", 12)]
    [InlineData("const x := -true + 1\n", 12)]
    public void TypeErrorInConstant_IsTheOnlyDiagnostic(string source, int column) {
        DiagnosticBag bag = TypeCheckSource(source);
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0002", d.Code);
        Assert.Equal(1, d.Range.Start.Line);
        Assert.Equal(column, d.Range.Start.Column);
    }

    // Two causes, two diagnostics: the inner division faults, and the outer `+` mixes kinds.
    [Fact]
    public void FaultBesideTypeError_ReportsBoth() {
        DiagnosticBag bag = TypeCheckSource("const x := (1 / 0) + \"a\"\n");
        Assert.Equal(["E0002", "E0207"], bag.Errors.Select(d => d.Code));
        Assert.Equal([(1, 12), (1, 13)], bag.Errors.Select(d => (d.Range.Start.Line, d.Range.Start.Column)));
    }

    [Fact]
    public void ParseErrorInConstant_IsNotAlsoE0207() {
        DiagnosticBag bag = TypeCheckSource("const x := 1 / \n");
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E2001", d.Code);
        Assert.Equal(1, d.Range.Start.Line);
        Assert.Equal(14, d.Range.Start.Column);
    }

    // `&&` and `||` short-circuit at run time, so an operand the left side decides is never
    // evaluated, and a fault in it is no fault.
    [Theory]
    [InlineData("const ZERO := 0\nconst x := ZERO != 0 && 10 / ZERO > 1\n")]
    [InlineData("const x := true || 1 / 0 > 0\n")]
    [InlineData("const x := false && 9223372036854775807 + 1 > 0\n")]
    public void ShortCircuitedOperand_IsNotFolded(string source) {
        DiagnosticBag bag = TypeCheckSource(source);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Theory]
    [InlineData("const x := true && 1 / 0 > 0\n", 20)]
    [InlineData("const x := false || 1 / 0 > 0\n", 21)]
    public void OperandTheLeftSideDoesNotDecide_IsFolded(string source, int column) =>
        AssertFoldFault(TypeCheckSource(source), "integer division by zero", line: 1, column: column);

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
        Assert.Equal(2, d.Range.Start.Line);
        Assert.Equal(12, d.Range.Start.Column);
    }
}
