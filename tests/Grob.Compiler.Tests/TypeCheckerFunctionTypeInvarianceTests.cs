using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>
/// Function types are compared invariantly at every parameter and return position
/// (D-326, D-461, R-97): <c>fn(int): int</c> is assignable only to <c>fn(int): int</c>, so
/// the <c>int</c> to <c>float</c> widening a plain value gets is refused inside a function
/// type, in both directions. An <see cref="GrobType.Unknown"/> position, as an inferred
/// lambda carries, stays permissive.
/// </summary>
public sealed class TypeCheckerFunctionTypeInvarianceTests {
    private static (CompilationUnit Unit, DiagnosticBag Diagnostics) TypeCheckSource(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source, bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        TypeChecker checker = new(bag, SharedCatalogue.Stdlib);
        checker.Check(unit);
        return (unit, bag);
    }

    private static void AssertSingleError(string source, string code, int line, int column) {
        (_, DiagnosticBag bag) = TypeCheckSource(source);
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal(code, d.Code);
        Assert.Equal(line, d.Range.Start.Line);
        Assert.Equal(column, d.Range.Start.Column);
    }

    private static void AssertNoErrors(string source) {
        (_, DiagnosticBag bag) = TypeCheckSource(source);
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));
    }

    // -----------------------------------------------------------------------
    // Binding: both directions, each position
    // -----------------------------------------------------------------------

    [Fact]
    public void Binding_IntFunctionToFloatFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: fn(float): float := g
            """, "E0001", 2, 24);

    [Fact]
    public void Binding_FloatFunctionToIntFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(float): float := (n) => n * 2.0
            h: fn(int): int := g
            """, "E0001", 2, 20);

    [Fact]
    public void Binding_ParameterOnlyDiffers_IntToFloat_IsE0001() =>
        AssertSingleError("""
            g: fn(int): float := (n) => 1.5
            h: fn(float): float := g
            """, "E0001", 2, 24);

    [Fact]
    public void Binding_ReturnOnlyDiffers_IntToFloat_IsE0001() =>
        AssertSingleError("""
            g: fn(float): int := (n) => 1
            h: fn(float): float := g
            """, "E0001", 2, 24);

    [Fact]
    public void Binding_ParameterOnlyDiffers_FloatToInt_IsE0001() =>
        AssertSingleError("""
            g: fn(float): int := (n) => 1
            h: fn(int): int := g
            """, "E0001", 2, 20);

    [Fact]
    public void Binding_ReturnOnlyDiffers_FloatToInt_IsE0001() =>
        AssertSingleError("""
            g: fn(int): float := (n) => 1.5
            h: fn(int): int := g
            """, "E0001", 2, 20);

    [Fact]
    public void Binding_SecondParameterDiffers_IsE0001() =>
        AssertSingleError("""
            g: fn(string, int): int := (s, n) => n
            h: fn(string, float): int := g
            """, "E0001", 2, 30);

    [Fact]
    public void Binding_ParameterOfFunctionTypedParameter_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(int): int): void {
                h: fn(float): float := g
            }
            """, "E0001", 2, 28);

    [Fact]
    public void Readonly_IntFunctionToFloatFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            readonly h: fn(float): float := g
            """, "E0001", 2, 33);

    // -----------------------------------------------------------------------
    // Nullable: the slot widens, the positions do not
    // -----------------------------------------------------------------------

    [Fact]
    public void Binding_IntFunctionToNullableFloatFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: (fn(float): float)? := g
            """, "E0001", 2, 27);

    [Fact]
    public void Binding_NullableIntFunctionToNullableFloatFunction_IsE0001() =>
        AssertSingleError("""
            g: (fn(int): int)? := (n) => n + 1
            h: (fn(float): float)? := g
            """, "E0001", 2, 27);

    [Fact]
    public void Binding_NonNullableParameterToNullableParameter_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: fn(int?): int := g
            """, "E0001", 2, 21);

    [Fact]
    public void Binding_NonNullableReturnToNullableReturn_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: fn(int): int? := g
            """, "E0001", 2, 21);

    [Fact]
    public void Binding_NullableParameterToNonNullableParameter_IsE0001() =>
        AssertSingleError("""
            g: fn(int?): int := (n) => 1
            h: fn(int): int := g
            """, "E0001", 2, 20);

    [Fact]
    public void Binding_FunctionToNullableSameFunction_IsAccepted() =>
        AssertNoErrors("""
            g: fn(float): float := (n) => n * 2.0
            h: (fn(float): float)? := g
            """);

    // -----------------------------------------------------------------------
    // Assignment, argument, return, default and struct field
    // -----------------------------------------------------------------------

    [Fact]
    public void Assignment_IntFunctionToFloatFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: fn(float): float := (n) => n * 2.0
            h = g
            """, "E0001", 3, 5);

    [Fact]
    public void Assignment_FloatFunctionToIntFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(float): float := (n) => n * 2.0
            h: fn(int): int := (n) => n + 1
            h = g
            """, "E0001", 3, 5);

    [Fact]
    public void Argument_IntFunctionToFloatFunction_IsE0004() =>
        AssertSingleError("""
            fn take(f: fn(float): float): void { }
            g: fn(int): int := (n) => n + 1
            take(g)
            """, "E0004", 3, 6);

    [Fact]
    public void Argument_FloatFunctionToIntFunction_IsE0004() =>
        AssertSingleError("""
            fn take(f: fn(int): int): void { }
            g: fn(float): float := (n) => n * 2.0
            take(g)
            """, "E0004", 3, 6);

    [Fact]
    public void Argument_ThroughFunctionValue_IntFunctionToFloatFunction_IsE0004() =>
        AssertSingleError("""
            take: fn(fn(float): float): void := (f) => { }
            g: fn(int): int := (n) => n + 1
            take(g)
            """, "E0004", 3, 6);

    [Fact]
    public void Return_IntFunctionToFloatFunction_IsE0005() =>
        AssertSingleError("""
            fn widen(g: fn(int): int): fn(float): float {
                return g
            }
            """, "E0005", 2, 12);

    [Fact]
    public void Return_FloatFunctionToIntFunction_IsE0005() =>
        AssertSingleError("""
            fn narrow(g: fn(float): float): fn(int): int {
                return g
            }
            """, "E0005", 2, 12);

    [Fact]
    public void ParameterDefault_IntFunctionToFloatFunction_IsE0004() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            fn take(f: fn(float): float = g): void { }
            """, "E0004", 2, 31);

    [Fact]
    public void StructField_IntFunctionToFloatFunction_IsE0001() =>
        AssertSingleError("""
            type H {
                f: fn(float): float
            }
            g: fn(int): int := (n) => n + 1
            h := H { f: g }
            """, "E0001", 5, 13);

    [Fact]
    public void StructFieldAssignment_IntFunctionToFloatFunction_IsE0001() =>
        AssertSingleError("""
            type H {
                f: fn(float): float
            }
            g: fn(int): int := (n) => n + 1
            h := H { f: (n) => n * 2.0 }
            h.f = g
            """, "E0001", 6, 7);

    // -----------------------------------------------------------------------
    // Nested function types
    // -----------------------------------------------------------------------

    [Fact]
    public void Nested_FunctionTypedParameterDiffers_IsE0001() =>
        AssertSingleError("""
            g: fn(fn(int): int): void := (f) => { }
            h: fn(fn(float): float): void := g
            """, "E0001", 2, 34);

    [Fact]
    public void Nested_FunctionTypedParameterDiffers_FloatToInt_IsE0001() =>
        AssertSingleError("""
            g: fn(fn(float): float): void := (f) => { }
            h: fn(fn(int): int): void := g
            """, "E0001", 2, 30);

    [Fact]
    public void Nested_FunctionTypedReturnDiffers_IsE0001() =>
        AssertSingleError("""
            g: fn(): fn(int): int := () => (n) => n + 1
            h: fn(): fn(float): float := g
            """, "E0001", 2, 30);

    [Fact]
    public void Nested_DeeplyNestedPositionDiffers_IsE0001() =>
        AssertSingleError("""
            g: fn(fn(fn(int): int): void): void := (f) => { }
            h: fn(fn(fn(float): int): void): void := g
            """, "E0001", 2, 42);

    // -----------------------------------------------------------------------
    // Positive: what must still be accepted
    // -----------------------------------------------------------------------

    [Fact]
    public void Binding_ExactMatch_IsAccepted() =>
        AssertNoErrors("""
            g: fn(int): int := (n) => n + 1
            h: fn(int): int := g
            """);

    [Fact]
    public void Binding_ExactMatchFloat_IsAccepted() =>
        AssertNoErrors("""
            g: fn(float): float := (n) => n * 2.0
            h: fn(float): float := g
            """);

    [Fact]
    public void Binding_ExactMatchMultipleParametersAndNested_IsAccepted() =>
        AssertNoErrors("""
            g: fn(string, fn(int): float, float?): int? := (s, f, x) => nil
            h: fn(string, fn(int): float, float?): int? := g
            """);

    [Fact]
    public void Binding_LambdaLiteralReturningNil_ToNullableReturn_IsAccepted() =>
        AssertNoErrors("""
            g: fn(string, fn(int): float, float?): int? := (s, f, x) => nil
            """);

    [Fact]
    public void Binding_LambdaLiteralReturningValue_ToNullableReturn_IsAccepted() =>
        AssertNoErrors("""
            g: fn(): int? := () => 1
            """);

    [Fact]
    public void Argument_LambdaLiteralReturningNil_ToNullableReturn_IsAccepted() =>
        AssertNoErrors("""
            fn take(f: fn(): string?): void { }
            take(() => nil)
            """);

    [Fact]
    public void Binding_LambdaLiteralReturningLambda_ToFunctionReturn_IsAccepted() =>
        AssertNoErrors("""
            g: fn(): fn(int): int := () => (n) => 1
            """);

    [Fact]
    public void Binding_LambdaLiteralReturningLambdaOfWrongType_StillRefused() =>
        AssertSingleError("""
            g: fn(): fn(int): int := () => (n) => "s"
            """, "E0001", 1, 26);

    [Fact]
    public void Binding_LambdaLiteralReturningLambda_ToValueReturn_StillRefused() =>
        AssertSingleError("""
            g: fn(): int := () => (n) => 1
            """, "E0001", 1, 17);

    [Fact]
    public void Binding_LambdaLiteralReturningWrongType_StillRefused() =>
        AssertSingleError("""
            g: fn(): int? := () => "s"
            """, "E0001", 1, 18);

    [Fact]
    public void Binding_InferredLambdaToConcreteFunction_IsAccepted() =>
        AssertNoErrors("""
            h: fn(float): float := (n) => n * 2.0
            k: fn(int): int := (n) => n + 1
            """);

    [Fact]
    public void Argument_InferredLambdaToFloatFunction_IsAccepted() =>
        AssertNoErrors("""
            fn take(f: fn(float): float): void { }
            take((n) => n * 2.0)
            """);

    [Fact]
    public void Argument_IntLiteralToFloatFunctionParameter_StillWidens() =>
        AssertNoErrors("""
            h: fn(float): float := (n) => n * 2.0
            r := h(2)
            """);

    [Fact]
    public void Argument_IntBindingToFloatFunctionParameter_StillWidens() =>
        AssertNoErrors("""
            h: fn(float): float := (n) => n * 2.0
            i := 2
            r := h(i)
            """);

    [Fact]
    public void Argument_FloatFunctionValueTakesAnIntThroughANestedCall_StillWidens() =>
        AssertNoErrors("""
            fn apply(f: fn(float): float): float {
                return f(3)
            }
            r := apply((n) => n * 2.0)
            """);

    [Fact]
    public void Binding_ExactMatchNullableFunctionParameter_IsAccepted() =>
        AssertNoErrors("""
            g: fn((fn(): int)?): void := (f) => { }
            h: fn((fn(): int)?): void := g
            """);

    [Fact]
    public void Assignment_DeclaredFunctionToInferredLambdaBinding_IsAccepted() =>
        AssertNoErrors("""
            fn id(g: fn(int): int): fn(int): int { return g }
            k := (n) => n
            k = id((n) => n + 1)
            """);

    // -----------------------------------------------------------------------
    // A lambda written at a typed site takes that site's return (D-465)
    // -----------------------------------------------------------------------

    [Fact]
    public void Binding_LambdaLiteralGivingIntToFloatReturn_IsAcceptedAsThatType() =>
        AssertNoErrors("""
            k: fn(): float := () => 1
            h: fn(): float := k
            """);

    [Fact]
    public void Assignment_LambdaLiteralGivingIntToFloatReturnBinding_IsAccepted() =>
        AssertNoErrors("""
            k: fn(): float := () => 1.5
            k = () => 1
            """);

    [Fact]
    public void Argument_LambdaLiteralGivingIntToFloatReturnParameter_IsAccepted() =>
        AssertNoErrors("""
            fn take(f: fn(): float): void { }
            take(() => 1)
            """);

    [Fact]
    public void Argument_LambdaLiteralGivingIntToAFunctionValuesFloatReturnParameter_IsAccepted() =>
        AssertNoErrors("""
            g: fn(fn(): float): void := (f) => { }
            g(() => 1)
            """);

    [Fact]
    public void StructField_LambdaLiteralGivingIntToFloatReturn_IsAcceptedInConstructionAndAssignment() =>
        AssertNoErrors("""
            type H {
                f: fn(): float
            }
            s := H { f: () => 1 }
            s.f = () => 2
            """);

    [Fact]
    public void Return_LambdaLiteralGivingIntToFloatReturn_IsAccepted() =>
        AssertNoErrors("""
            fn mk(): fn(): float { return () => 1 }
            """);

    [Fact]
    public void ParameterDefault_LambdaLiteralGivingIntToFloatReturn_IsAccepted() =>
        AssertNoErrors("""
            fn f(g: fn(): float = () => 1): void { }
            f()
            """);

    [Fact]
    public void ArrayLiteral_LambdaElementsUnderAFloatReturnAnnotation_AreAcceptedAsThatType() =>
        AssertNoErrors("""
            xs: (fn(): float)[] := [() => 1, () => 2]
            h: fn(): float := xs[0]
            """);

    [Fact]
    public void ArrayLiteral_NestedLambdaElementsUnderANestedFloatReturnAnnotation_AreAccepted() =>
        AssertNoErrors("""
            xs: (fn(): float)[][] := [[() => 1], [() => 2]]
            h: fn(): float := xs[0][0]
            """);

    [Fact]
    public void ArrayElement_LambdaLiteralArrayStoredIntoANestedFloatReturnArray_IsAccepted() =>
        AssertNoErrors("""
            xss: (fn(): float)[][] := [[() => 1.5]]
            xss[0] = [() => 1]
            xss.append([() => 2])
            xss.insert(0, [() => 3])
            """);

    [Fact]
    public void MapValue_LambdaLiteralArrayStoredIntoAFloatReturnArrayValue_IsAccepted() =>
        AssertNoErrors("""
            fn use(m: map<string, (fn(): float)[]>): void {
                m.set("k", [() => 1])
                m["j"] = [() => 2]
            }
            """);

    [Fact]
    public void ArrayElement_HeldArrayOfContextFreeLambdasStoredIntoANestedFloatReturnArray_IsE0001() =>
        AssertSingleError("""
            xss: (fn(): float)[][] := [[() => 1.5]]
            ys := [() => 1]
            xss[0] = ys
            """, "E0001", 3, 10);

    [Fact]
    public void Binding_LambdaReturningAnArrayOfLambdasToAFloatReturnArray_IsAccepted() =>
        AssertNoErrors("""
            g: fn(): (fn(): float)[] := () => [() => 1]
            h: fn(): float := g()[0]
            """);

    // A block lambda whose results mix an array literal of lambdas with other values: the
    // literal takes the element type, and each other result is checked as itself.
    [Theory]
    [InlineData("g: fn(int): (fn(): float)[] := (x) => {\n    if (true) {\n        return x\n    }\n    [() => 1]\n}")]
    [InlineData("xs: (fn(): float)[] := [() => 1.5]\ng: fn(): (fn(): float)[] := () => {\n    if (true) {\n        return xs\n    }\n    [() => 1]\n}")]
    [InlineData("g: fn(): (fn(): float)[]? := () => {\n    if (true) {\n        return nil\n    }\n    [() => 1]\n}")]
    [InlineData("g: fn(): (fn(): float)[][] := () => [[() => 1]]")]
    [InlineData("h: fn(): float := () => 2.5\ng: fn(): (fn(): float)[] := () => [h]")]
    public void Binding_LambdaArrayResultsBesideOtherResults_AreAccepted(string source) =>
        AssertNoErrors(source);

    [Fact]
    public void Binding_LambdaArrayResultBesideNilForANonNullableArrayReturn_IsE0001() =>
        AssertSingleError("""
            g: fn(): (fn(): float)[] := () => {
                if (true) {
                    return nil
                }
                [() => 1]
            }
            """, "E0001", 1, 29);

    [Fact]
    public void Binding_LambdaArrayResultBesideAHeldArrayThatDoesNotFit_IsE0001() =>
        AssertSingleError("""
            ys := [() => 1]
            g: fn(): (fn(): float)[] := () => {
                if (true) {
                    return ys
                }
                [() => 1]
            }
            """, "E0001", 2, 29);

    [Fact]
    public void Binding_LambdaReturningAHeldArrayOfLambdasToAFloatReturnArray_IsE0001() =>
        AssertSingleError("""
            xs := [() => 1]
            g: fn(): (fn(): float)[] := () => xs
            """, "E0001", 2, 29);

    [Fact]
    public void ArrayElement_LambdaLiteralStoredIntoAFloatReturnArray_IsAccepted() =>
        AssertNoErrors("""
            xs: (fn(): float)[] := [() => 1.5]
            xs[0] = () => 1
            xs.append(() => 2)
            xs.insert(0, () => 3)
            """);

    [Fact]
    public void Binding_NestedLambdaLiteralGivingIntToNestedFloatReturn_IsAccepted() =>
        AssertNoErrors("""
            k: fn(): fn(): float := () => () => 1
            h: fn(): float := k()
            """);

    // Each result is checked against the returned function type on its own, so two lambda
    // results of different returns both take fn(): float where their shapes do not combine.
    [Fact]
    public void Binding_BlockLambdaReturningTwoLambdasToNestedFloatReturn_IsAccepted() =>
        AssertNoErrors("""
            g: fn(): fn(): float := () => {
                if (true) {
                    return () => 1
                }
                return () => 2.5
            }
            """);

    [Fact]
    public void Binding_LambdaResultOfTheDeclaredNestedType_IsAccepted() =>
        AssertNoErrors("""
            fn id(f: fn(): float): fn(): float { return f }
            g: fn(): fn(): float := () => id(() => 1)
            """);

    [Fact]
    public void Binding_LambdaResultOfAnotherDeclaredNestedType_IsE0001() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            g: fn(): fn(): float := () => id(() => 1)
            """, "E0001", 2, 25);

    [Fact]
    public void Binding_LambdaResultNilForANullableNestedReturn_IsAccepted() =>
        AssertNoErrors("""
            g: fn(): (fn(): float)? := () => nil
            """);

    [Fact]
    public void Binding_LambdaResultOfUnknownTypeForANestedReturn_IsAccepted() =>
        AssertNoErrors("""
            g: fn(int): fn(): float := (x) => x
            """);

    [Fact]
    public void Binding_LambdaResultNotAFunctionForANestedReturn_IsE0001() =>
        AssertSingleError("""
            g: fn(): fn(): float := () => 1
            """, "E0001", 1, 25);

    [Fact]
    public void Binding_BlockLambdaReturningIntToFloatReturn_IsAccepted() =>
        AssertNoErrors("""
            k: fn(): float := () => {
                return 1
            }
            """);

    [Fact]
    public void Binding_LambdaLiteralGivingIntToNullableFloatReturn_IsE0001() =>
        AssertSingleError("""
            k: fn(): float? := () => 1
            """, "E0001", 1, 20);

    // -----------------------------------------------------------------------
    // A lambda with no typed context has the return its body gives, compared
    // invariantly as a declared function's is (D-465)
    // -----------------------------------------------------------------------

    [Fact]
    public void Binding_ContextFreeLambdaToFloatReturn_IsE0001() =>
        AssertSingleError("""
            k := () => 1
            h: fn(): float := k
            """, "E0001", 2, 19);

    [Fact]
    public void Binding_ContextFreeLambdaReturningNilToNullableReturn_IsE0001() =>
        AssertSingleError("""
            g := () => nil
            h: fn(): int? := g
            """, "E0001", 2, 18);

    [Fact]
    public void Binding_ReassignedWithAnotherLambda_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            k := () => 1
            k = () => 2
            h: fn(): float := k
            """, "E0001", 3, 19);

    [Fact]
    public void Binding_ReassignedWithDeclaredReturnFunction_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            k := () => 1
            k = id(() => 2)
            h: fn(): float := k
            """, "E0001", 4, 19);

    [Fact]
    public void Binding_DeclaredReturnThenAnotherLambda_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            k := () => 1
            k = id(() => 2)
            k = () => 3
            h: fn(): float := k
            """, "E0001", 5, 19);

    [Fact]
    public void Binding_AliasTakenBeforeAReassignment_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            k := () => 1
            j := k
            k = id(() => 2)
            h: fn(): float := j
            """, "E0001", 5, 19);

    [Fact]
    public void Binding_ReassignedWithTernaryOfLambdaAndDeclaredReturn_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            c := true
            k := () => 1
            k = c ? () => 2 : id(() => 3)
            h: fn(): float := k
            """, "E0001", 5, 19);

    [Fact]
    public void Binding_ReassignedWithDeclaredReturnFunction_IsRefusedForAFloatParameter() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fn take(f: fn(): float): void { }
            k := () => 1
            k = id(() => 2)
            take(k)
            """, "E0004", 5, 6);

    [Fact]
    public void Binding_RefusedAssignment_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): string): fn(): string { return f }
            k := () => 1
            k = id(() => "s")
            h: fn(): int := k
            """, "E0001", 3, 5);

    [Fact]
    public void Binding_ReassignedWithLambdaReturningADeclaredFunction_IsRefusedOneLevelDown() =>
        AssertSingleError("""
            fn make(): fn(): int { return () => 2 }
            k := () => () => 1
            k = () => make()
            h: fn(): fn(): float := k
            """, "E0001", 4, 25);

    [Fact]
    public void Binding_ReassignedWithLambdaOfUntrackedReturn_IsRefusedForANestedFloatReturn() =>
        AssertSingleError("""
            k := (a) => () => 1
            k = (x) => x
            h: fn(int): fn(): float := k
            """, "E0001", 3, 28);

    [Fact]
    public void ReadonlyBinding_RefusedReassignment_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            readonly k := () => 1
            k = id(() => 2)
            h: fn(): int := k
            """, "E0202", 3, 1);

    [Fact]
    public void Binding_NestedLambdaToNestedFloatReturn_IsE0001() =>
        AssertSingleError("""
            k := () => () => 1
            k = () => () => 2
            h: fn(): fn(): float := k
            """, "E0001", 3, 25);

    [Fact]
    public void Binding_ReassignedWithNestedDeclaredReturn_IsRefusedAtEveryLevel() =>
        AssertSingleError("""
            fn id(f: fn(): fn(): int): fn(): fn(): int { return f }
            k := () => () => 1
            k = id(() => () => 2)
            h: fn(): fn(): float := k
            """, "E0001", 4, 25);

    [Fact]
    public void Binding_NestedAliasTakenBeforeAReassignment_IsRefusedForANestedFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): fn(): int): fn(): fn(): int { return f }
            k := () => () => 1
            j := k
            k = id(() => () => 2)
            h: fn(): fn(): float := j
            """, "E0001", 5, 25);

    [Fact]
    public void Binding_TernaryOfNestedLambdasReassignedWithNestedDeclaredReturn_IsRefusedAtEveryLevel() =>
        AssertSingleError("""
            fn id(f: fn(): fn(): int): fn(): fn(): int { return f }
            c := true
            k := c ? () => () => 1 : () => () => 2
            k = id(() => () => 3)
            h: fn(): fn(): float := k
            """, "E0001", 5, 25);

    [Fact]
    public void Binding_CombinedShapeWithAReturnBoundReassignedWithADeclaredReturn_IsRefusedAtEveryLevel() =>
        AssertSingleError("""
            fn id(f: fn(int): fn(): int): fn(int): fn(): int { return f }
            c := true
            k := c ? (x) => x : (y) => () => 1
            k = id((z) => () => 2)
            h: fn(int): fn(): float := k
            """, "E0001", 5, 28);

    [Fact]
    public void Binding_CombinedShapeWithAReturnBound_IsRefusedForANestedFloatReturn() =>
        AssertSingleError("""
            c := true
            k := c ? (x) => x : (y) => () => 1
            k = (z) => () => 2
            h: fn(int): fn(): float := k
            """, "E0001", 4, 28);

    // D-461's source-order limit went with the provenance (D-465): the read in 'use' is
    // refused whatever a function body the checker reaches later assigns to k.
    [Fact]
    public void Binding_ReadInAnEarlierFunctionBody_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            k := () => 1
            fn use(): void {
                h: fn(): float := k
            }
            fn reset(): void {
                k = id(() => 2)
            }
            """, "E0001", 4, 23);

    [Fact]
    public void StructField_AssignedALambda_IsADeclaredTypeAndRefusedForAFloatReturn() =>
        AssertSingleError("""
            type H {
                f: fn(): int
            }
            s := H { f: () => 1 }
            s.f = () => 2
            h: fn(): float := s.f
            """, "E0001", 6, 19);

    [Fact]
    public void ArrayElement_HoldingAContextFreeLambda_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fs := [() => 1]
            h: fn(): float := fs[0]
            """, "E0001", 2, 19);

    // -----------------------------------------------------------------------
    // An array's element type is invariant when lambdas give it (D-351, D-465)
    // -----------------------------------------------------------------------

    [Fact]
    public void ArrayAlias_OfContextFreeLambdasToFloatReturnElements_IsE0001() =>
        AssertSingleError("""
            xs := [() => 1]
            ys: (fn(): float)[] := xs
            """, "E0001", 2, 24);

    [Fact]
    public void ArrayAlias_OfContextFreeLambdasToNullableReturnElements_IsE0001() =>
        AssertSingleError("""
            xs := [() => 1]
            ys: (fn(): int?)[] := xs
            """, "E0001", 2, 23);

    [Fact]
    public void ArrayElement_WholeArrayReassignedWithADeclaredReturn_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs = [id(() => 2)]
            h: fn(): float := fs[0]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_ReadFromALambdasArrayResult_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fn mk(f: fn(): (fn(): int)[]): fn(): (fn(): int)[] { return f }
            k := () => [() => 1]
            k = mk(() => [id(() => 2)])
            h: fn(): float := k()[0]
            """, "E0001", 5, 19);

    [Fact]
    public void Binding_TernaryWithTheDeclaredReturnFirst_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            c := true
            k := c ? id(() => 2) : () => 1
            h: fn(): float := k
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_StoredANativeHeldAsAValue_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fs := [(x) => 1]
            fs[0] = math.sqrt
            h: fn(float): float := fs[0]
            """, "E0001", 3, 24);

    // -----------------------------------------------------------------------
    // A store into an element or a map value is compared the same way (D-465)
    // -----------------------------------------------------------------------

    [Fact]
    public void ArrayElement_StoredADeclaredReturnFunction_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs[0] = id(() => 2)
            h: fn(): float := fs[0]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_StoredAnotherLambda_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fs := [() => 1]
            fs[0] = () => 2
            h: fn(): float := fs[0]
            """, "E0001", 3, 19);

    [Fact]
    public void ArrayElement_DeclaredReturnThenAnotherLambda_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs[0] = id(() => 2)
            fs[0] = () => 3
            h: fn(): float := fs[0]
            """, "E0001", 5, 19);

    [Fact]
    public void ArrayElement_StoredThroughAGrouping_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            (fs)[0] = id(() => 2)
            h: fn(): float := fs[0]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_AppendedADeclaredReturnFunction_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs.append(id(() => 2))
            h: fn(): float := fs[0]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_InsertedADeclaredReturnFunction_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs.insert(0, id(() => 2))
            h: fn(): float := fs[0]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_AppendedAnotherLambda_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fs := [() => 1]
            fs.append(() => 2)
            h: fn(): float := fs[0]
            """, "E0001", 3, 19);

    [Fact]
    public void ArrayElement_StoredANestedArraysElement_IsRefusedAtThatDepth() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fss := [[() => 1]]
            fss[0][0] = id(() => 2)
            h: fn(): float := fss[0][0]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayElement_RefusedStore_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): string): fn(): string { return f }
            fs := [() => 1]
            fs[0] = id(() => "s")
            h: fn(): int := fs[0]
            """, "E0001", 3, 9);

    [Fact]
    public void ArrayElement_RefusedAppend_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): string): fn(): string { return f }
            fs := [() => 1]
            fs.append(id(() => "s"))
            h: fn(): int := fs[0]
            """, "E0004", 3, 11);

    // A store refused for its index, not its value, is refused all the same: the array
    // keeps what it held, so the later read adds no dependent error.
    [Fact]
    public void ArrayElement_InsertRefusedForItsIndex_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs.insert("bad", id(() => 2))
            h: fn(): int := fs[0]
            """, "E0004", 3, 11);

    // An index that is itself an error was refused where it was written: the store is
    // refused with no second index error, so the array keeps what it held.
    [Fact]
    public void ArrayElement_InsertAtAnUndefinedIndex_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs.insert(missing, id(() => 2))
            h: fn(): int := fs[0]
            """, "E1001", 3, 11);

    // An index assignment through an index that is itself an error is refused the same way.
    [Fact]
    public void ArrayElement_IndexAssignmentAtAnUndefinedIndex_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            fs[missing] = id(() => 2)
            h: fn(): int := fs[0]
            """, "E1001", 3, 4);

    // An index of unknown type could be an int, so the store is accepted, and the read is
    // refused for the element's own return.
    [Fact]
    public void ArrayElement_InsertAtAnUnknownIndex_IsAcceptedAndAFloatReturnReadIsRefused() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            mk := (i) => {
                fs := [() => 1]
                fs.insert(i, id(() => 2))
                h: fn(): float := fs[0]
                return 1
            }
            """, "E0001", 5, 23);

    // The erroneous index does not stop the value being checked.
    [Fact]
    public void ArrayElement_InsertAtAnUndefinedIndexOfAMismatchedValue_ReportsBoth() {
        (_, DiagnosticBag bag) = TypeCheckSource("""
            fn id(f: fn(): string): fn(): string { return f }
            fs := [() => 1]
            fs.insert(missing, id(() => "s"))
            """);
        Assert.Collection(bag.Errors,
            d => {
                Assert.Equal("E1001", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(11, d.Range.Start.Column);
            },
            d => {
                Assert.Equal("E0004", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(20, d.Range.Start.Column);
            });
    }

    // The index is refused, but the value is checked all the same: one error for each.
    [Fact]
    public void ArrayElement_InsertRefusedForItsIndexAndItsValue_ReportsBoth() {
        (_, DiagnosticBag bag) = TypeCheckSource("""
            fn id(f: fn(): string): fn(): string { return f }
            fs := [() => 1]
            fs.insert("bad", id(() => "s"))
            """);
        Assert.Collection(bag.Errors,
            d => {
                Assert.Equal("E0004", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(11, d.Range.Start.Column);
            },
            d => {
                Assert.Equal("E0004", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(18, d.Range.Start.Column);
            });
    }

    [Fact]
    public void ReadonlyArrayElement_RefusedStore_AddsNoSecondError() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            readonly fs := [() => 1]
            fs[0] = id(() => 2)
            h: fn(): int := fs[0]
            """, "E0204", 3, 1);

    [Fact]
    public void ArrayElement_AliasTakenBeforeAStore_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fs := [() => 1]
            ys := fs
            fs[0] = id(() => 2)
            h: fn(): float := ys[0]
            """, "E0001", 5, 19);

    [Fact]
    public void ArrayElement_StoredAValueWithNoTrackedShape_IsRefusedForAFloatReturn() =>
        AssertSingleError("""
            fs := [() => 1]
            fs[0] = fs[0]
            h: fn(): float := fs[0]
            """, "E0001", 3, 19);

    [Fact]
    public void ArrayElement_StoredIntoAnArrayWithNoTrackedShape_ChangesNothing() =>
        AssertNoErrors("""
            g: fn(float): float := (x) => x
            fs := [math.sqrt]
            fs[0] = g
            fs.append(g)
            """);

    // A map's value shape is always declared until a map literal takes a function type
    // (R-100), so a store cannot be seen to clear it; these pin that the store's path
    // keeps a declared value refused and a matching one accepted.
    [Fact]
    public void MapValue_StoredADeclaredReturnFunction_StaysDeclared() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fn use(m: map<string, fn(): int>): void {
                m["k"] = id(() => 2)
                (m)["i"] = id(() => 4)
                m.set("j", id(() => 3))
                h: fn(): float := m.values[0]
            }
            """, "E0001", 6, 23);

    // A set refused for its key records nothing, as an insert refused for its index does;
    // until R-100 the value shape is declared, so this pins the one error and the value check.
    [Fact]
    public void MapValue_SetRefusedForItsKey_ReportsTheKeyOnly() =>
        AssertSingleError("""
            fn id(f: fn(): int): fn(): int { return f }
            fn use(m: map<string, fn(): int>): void {
                m.set(1, id(() => 2))
                h: fn(): int := m.values[0]
            }
            """, "E0004", 3, 11);

    // An undefined key adds no second key error, and the value is still checked.
    [Fact]
    public void MapValue_SetAtAnUndefinedKeyOfAMismatchedValue_ReportsBoth() {
        (_, DiagnosticBag bag) = TypeCheckSource("""
            fn id(f: fn(): string): fn(): string { return f }
            fn use(m: map<string, fn(): int>): void {
                m.set(missing, id(() => "s"))
            }
            """);
        Assert.Collection(bag.Errors,
            d => {
                Assert.Equal("E1001", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(11, d.Range.Start.Column);
            },
            d => {
                Assert.Equal("E0004", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(20, d.Range.Start.Column);
            });
    }

    [Fact]
    public void MapValue_SetRefusedForItsKeyAndItsValue_ReportsBoth() {
        (_, DiagnosticBag bag) = TypeCheckSource("""
            fn id(f: fn(): string): fn(): string { return f }
            fn use(m: map<string, fn(): int>): void {
                m.set(1, id(() => "s"))
            }
            """);
        Assert.Collection(bag.Errors,
            d => {
                Assert.Equal("E0004", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(11, d.Range.Start.Column);
            },
            d => {
                Assert.Equal("E0004", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(14, d.Range.Start.Column);
            });
    }

    [Fact]
    public void MapValueArray_StoredADeclaredReturnFunction_KeepsAMatchingReadAccepted() =>
        AssertNoErrors("""
            fn id(f: fn(): int): fn(): int { return f }
            fn use(m: map<string, (fn(): int)[]>): void {
                (m["k"] ?? [])[0] = id(() => 2)
                h: fn(): int := (m["k"] ?? [])[0]
            }
            """);
}
