using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>TypeChecker tests for array element-type tracking (D-351).</summary>
public sealed class ArrayElementTypeCheckerTests {
    private static (CompilationUnit Unit, DiagnosticBag Diagnostics) TypeCheckSource(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source, bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        TypeChecker checker = new(bag, SharedCatalogue.Stdlib);
        checker.Check(unit);
        return (unit, bag);
    }

    private static DiagnosticBag Check(string source) => TypeCheckSource(source).Diagnostics;

    /// <summary>
    /// Asserts the bag holds exactly one error with the full diagnostic contract — code
    /// AND 1-based line AND column (equality, per the pre-PR review discipline that a
    /// compiler-layer negative test pin its position, not only its code).
    /// </summary>
    private static void AssertSingleError(DiagnosticBag bag, string code, int line, int column) {
        Diagnostic diag = Assert.Single(bag.Errors);
        Assert.Equal(code, diag.Code);
        Assert.Equal(line, diag.Range.Start.Line);
        Assert.Equal(column, diag.Range.Start.Column);
    }

    // ------------------------------------------------------------------
    // Array literal inference.
    // ------------------------------------------------------------------

    [Fact]
    public void IntArrayLiteral_InfersIntElementType_RejectsStringOnAssignment() {
        // Proves [1, 2, 3] carries a real int element type, not just the bare Array tag:
        // assigning it to a string[]-annotated binding is now caught.
        DiagnosticBag bag = Check("items: string[] := [1, 2, 3]\n");
        AssertSingleError(bag, "E0001", 1, 20);
    }

    [Fact]
    public void IntArrayLiteral_AssignedToIntArrayAnnotation_NoDiagnostics() {
        DiagnosticBag bag = Check("items: int[] := [1, 2, 3]\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Fact]
    public void HeterogeneousArrayLiteral_IntAndString_ReportsE0001() {
        DiagnosticBag bag = Check("items := [1, \"a\"]\n");
        AssertSingleError(bag, "E0001", 1, 14);
    }

    [Fact]
    public void HeterogeneousArrayLiteral_IntAndFloat_Widens_NoDiagnostics() {
        // int/float mixing widens to float, mirroring UnifyTernaryArms elsewhere in the
        // corpus (ternary arms, switch-expression arms) — the one documented widening rule.
        DiagnosticBag bag = Check("items: float[] := [1, 2.5]\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // Function parameter / argument enforcement.
    // ------------------------------------------------------------------

    [Fact]
    public void FunctionTakingIntArray_RejectsStringArrayArgument() {
        DiagnosticBag bag = Check("""
            fn f(xs: int[]): int { return 0 }
            strs: string[] := ["a", "b"]
            f(strs)
            """);
        AssertSingleError(bag, "E0004", 3, 3);
    }

    [Fact]
    public void FunctionTakingIntArray_AcceptsIntArrayArgument() {
        DiagnosticBag bag = Check("""
            fn f(xs: int[]): int { return 0 }
            nums: int[] := [1, 2, 3]
            f(nums)
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Fact]
    public void FunctionTakingIntArray_AcceptsIntArrayLiteralArgument() {
        DiagnosticBag bag = Check("""
            fn f(xs: int[]): int { return 0 }
            f([1, 2, 3])
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // Index read.
    // ------------------------------------------------------------------

    [Fact]
    public void IndexRead_OnIntArray_ResolvesToIntElementType() {
        // arr[0] used where a string is expected on an int[] is now a real type error —
        // proving VisitIndex no longer returns unconditional Unknown.
        DiagnosticBag bag = Check("""
            nums: int[] := [1, 2, 3]
            s: string := nums[0]
            """);
        AssertSingleError(bag, "E0001", 2, 14);
    }

    [Fact]
    public void IndexRead_OnIntArray_AssignableToInt_NoDiagnostics() {
        DiagnosticBag bag = Check("""
            nums: int[] := [1, 2, 3]
            n: int := nums[0]
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // Index write — closes the A2 gap.
    // ------------------------------------------------------------------

    [Fact]
    public void IndexWrite_StringOnIntArray_ReportsE0001() {
        DiagnosticBag bag = Check("""
            nums: int[] := [1, 2, 3]
            nums[0] = "x"
            """);
        AssertSingleError(bag, "E0001", 2, 11);
    }

    [Fact]
    public void IndexWrite_IntOnIntArray_NoDiagnostics() {
        DiagnosticBag bag = Check("""
            nums: int[] := [1, 2, 3]
            nums[0] = 42
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // for...in.
    // ------------------------------------------------------------------

    [Fact]
    public void ForIn_OverIntArrayLiteral_TypesItemAsInt() {
        DiagnosticBag bag = Check("""
            sum: string := ""
            for x in [1, 2, 3] {
                sum = x
            }
            """);
        AssertSingleError(bag, "E0001", 3, 11);
    }

    [Fact]
    public void ForIn_OverIntArray_ArithmeticOnItem_NoDiagnostics() {
        DiagnosticBag bag = Check("""
            nums: int[] := [1, 2, 3]
            sum := 0
            for x in nums {
                sum = sum + x
            }
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // Struct fields.
    // ------------------------------------------------------------------

    [Fact]
    public void StructConstruction_WrongArrayElementTypeForField_ReportsE0001() {
        DiagnosticBag bag = Check("""
            type T { tags: int[] }
            t := T { tags: ["a", "b"] }
            """);
        AssertSingleError(bag, "E0001", 2, 16);
    }

    [Fact]
    public void StructConstruction_CorrectArrayElementTypeForField_NoDiagnostics() {
        DiagnosticBag bag = Check("""
            type T { tags: int[] }
            t := T { tags: [1, 2] }
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // Distinct types, §3.1.1.
    // ------------------------------------------------------------------

    [Fact]
    public void IntArray_AssignedToStringArrayAnnotation_ReportsE0001() {
        DiagnosticBag bag = Check("""
            nums: int[] := [1, 2, 3]
            strs: string[] := nums
            """);
        AssertSingleError(bag, "E0001", 2, 19);
    }

    // ------------------------------------------------------------------
    // Nested arrays (T[][]) — the recursive element-descriptor branch.
    // ------------------------------------------------------------------

    [Fact]
    public void NestedIntArrayLiteral_AssignedToStringNestedArrayAnnotation_ReportsE0001() {
        DiagnosticBag bag = Check("matrix: string[][] := [[1, 2], [3, 4]]\n");
        AssertSingleError(bag, "E0001", 1, 23);
    }

    [Fact]
    public void NestedIntArrayLiteral_AssignedToIntNestedArrayAnnotation_NoDiagnostics() {
        DiagnosticBag bag = Check("matrix: int[][] := [[1, 2], [3, 4]]\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Fact]
    public void IndexNode_HasNoResolvedTypeOrDeclaration_PerD348() {
        // §3.1.1 is scoped to identifier nodes (plus StructConstructionExpr/SwitchExprNode);
        // IndexExpr carries neither property, per D-348 — element typing does not extend
        // the invariant there.
        (CompilationUnit unit, DiagnosticBag bag) = TypeCheckSource("""
            nums: int[] := [1, 2, 3]
            n: int := nums[0]
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
        VarDeclStmt indexDecl = Assert.IsType<VarDeclStmt>(unit.TopLevel[1]);
        Assert.IsType<IndexExpr>(indexDecl.Initializer);
    }

    // ------------------------------------------------------------------
    // Heterogeneous nominal / nested element identity (CodeRabbit, PR #140):
    // matching flat kinds are not enough — [A{}, B{}] and [[1], ["a"]] must
    // still be rejected so a T[] literal cannot smuggle a U element.
    // ------------------------------------------------------------------

    [Fact]
    public void HeterogeneousArrayLiteral_DifferentNamedStructs_ReportsE0001() {
        DiagnosticBag bag = Check("""
            type A { x: int }
            type B { x: int }
            items := [A { x: 1 }, B { x: 2 }]
            """);
        AssertSingleError(bag, "E0001", 3, 23);
    }

    [Fact]
    public void HomogeneousNamedStructArrayLiteral_NoDiagnostics() {
        DiagnosticBag bag = Check("""
            type A { x: int }
            items := [A { x: 1 }, A { x: 2 }]
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Fact]
    public void HeterogeneousArrayLiteral_NestedElementTypeMismatch_ReportsE0001() {
        DiagnosticBag bag = Check("items := [[1], [\"a\"]]\n");
        AssertSingleError(bag, "E0001", 1, 16);
    }

    [Fact]
    public void HomogeneousNestedArrayLiteral_NoDiagnostics() {
        DiagnosticBag bag = Check("items := [[1], [2, 3]]\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // The inner arrays of a nested literal combine in any order (D-463): an
    // empty inner array first takes a later one's element type, as one last
    // already left it.
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("[[], [1]]")]
    [InlineData("[[1], []]")]
    public void NestedArrayLiteral_EmptyInnerArrayBesideAnIntOne_IsRefusedForStringArrays(string literal) {
        DiagnosticBag bag = Check($"items: string[][] := {literal}\n");
        AssertSingleError(bag, "E0001", 1, 22);
    }

    [Fact]
    public void NestedArrayLiteral_EmptyInnerArrayFirst_StillChecksTheInnerArraysAfterIt() {
        DiagnosticBag bag = Check("items := [[], [1], [\"a\"]]\n");
        AssertSingleError(bag, "E0001", 1, 20);
    }

    [Fact]
    public void NestedArrayLiteral_DifferentNamedStructInnerArrays_ReportsE0001() {
        DiagnosticBag bag = Check("""
            type A { x: int }
            type B { x: int }
            items := [[A { x: 1 }], [B { x: 2 }]]
            """);
        AssertSingleError(bag, "E0001", 3, 25);
    }

    [Fact]
    public void NestedArrayLiteral_ThreeLevelsMismatched_ReportsE0001() {
        DiagnosticBag bag = Check("items := [[[1]], [[\"a\"]]]\n");
        AssertSingleError(bag, "E0001", 1, 18);
    }

    // Inner arrays are invariant, as whole arrays are: an int row and a float row do not
    // combine to a float[][] in either order, so no int is read as a float.
    [Theory]
    [InlineData("[[1], [2.5]]", 26)]
    [InlineData("[[2.5], [1]]", 28)]
    public void NestedArrayLiteral_IntAndFloatInnerArrays_AreRefusedInEitherOrder(string literal, int column) {
        DiagnosticBag bag = Check($"rows: float[][] := {literal}\n");
        Diagnostic first = bag.Errors.First();
        Assert.Equal("E0001", first.Code);
        Assert.Equal(1, first.Range.Start.Line);
        Assert.Equal(column, first.Range.Start.Column);
    }

    // An inner array already refused for its own elements adds no second error.
    [Fact]
    public void NestedArrayLiteral_InnerArrayAlreadyRefused_ReportsItOnce() {
        DiagnosticBag bag = Check("items := [[1, \"a\"], [1]]\n");
        AssertSingleError(bag, "E0001", 1, 15);
    }

    // The refused inner array leaves the literal's element unknown whichever comes first, so
    // the annotation adds no second error for the same cause.
    [Theory]
    [InlineData("[[1, \"a\"], [2]]", 23)]
    [InlineData("[[2], [1, \"a\"]]", 28)]
    public void NestedArrayLiteral_InnerArrayAlreadyRefused_AnnotationAddsNoSecondErrorInEitherOrder(string literal, int column) {
        DiagnosticBag bag = Check($"rows: int[][] := {literal}\n");
        AssertSingleError(bag, "E0001", 1, column);
    }

    // R-86's nested literal: an annotated int binding names its element type where an
    // inferred one does not, and two inner arrays combine whichever names it.
    [Theory]
    [InlineData("[[v26, 2], [2, v25]]")]
    [InlineData("[[2, v25], [v26, 2]]")]
    public void NestedArrayLiteral_AnnotatedAndInferredIntInnerArrays_IsAccepted(string literal) {
        DiagnosticBag bag = Check($"""
            v25 := 2
            v26: int := v25
            m := {literal}
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Theory]
    [InlineData("[[x], [1]]")]
    [InlineData("[[1], [x]]")]
    public void NestedArrayLiteral_InnerArrayOfUnknownElements_IsPermissive(string literal) {
        DiagnosticBag bag = Check($"k := (x) => {literal}\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // An element of unknown type gives no constraint, so the inner array beside it is still
    // compared with its siblings (D-463), as `[[[1]], [["a"]]]` is.
    [Fact]
    public void NestedArrayLiteral_UnknownElementBesideAConflictingInnerArray_IsE0001() {
        DiagnosticBag bag = Check("k := (x) => [[x, [1]], [[\"a\"]]]\n");
        AssertSingleError(bag, "E0001", 1, 24);
    }

    // The flat rule is untouched: after an element of unknown type, scalar kinds are not
    // compared, so the rows of this literal give no constraint to compare.
    [Fact]
    public void NestedArrayLiteral_UnknownElementBesideScalarRowsOfAnotherKind_IsPermissive() {
        DiagnosticBag bag = Check("k := (x) => [[x, 1], [\"a\"]]\n");
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // ------------------------------------------------------------------
    // Parameter defaults (CodeRabbit, PR #140): CheckParameterDefaults must
    // enforce array-element compatibility and struct nominal identity, not
    // only the flat Array/Struct tag — mirroring the argument path and the
    // struct-field-default path.
    // ------------------------------------------------------------------

    [Fact]
    public void ParameterDefault_WrongArrayElementType_ReportsE0004() {
        DiagnosticBag bag = Check("""
            fn f(xs: int[] = ["a"]): int { return 0 }
            """);
        AssertSingleError(bag, "E0004", 1, 18);
    }

    [Fact]
    public void ParameterDefault_CorrectArrayElementType_NoDiagnostics() {
        DiagnosticBag bag = Check("""
            fn f(xs: int[] = [1, 2]): int { return 0 }
            """);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    [Fact]
    public void ParameterDefault_WrongNamedStruct_ReportsE0004() {
        DiagnosticBag bag = Check("""
            type A { x: int }
            type B { x: int }
            fn f(s: A = B { x: 1 }): int { return 0 }
            """);
        AssertSingleError(bag, "E0004", 3, 13);
    }
}
