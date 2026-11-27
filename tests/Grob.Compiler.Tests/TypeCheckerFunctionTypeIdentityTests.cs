using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>
/// A struct in a function type's parameter or return is compared by its declared name, and an
/// array or a map there, the element of an array of functions and the value of a map of
/// functions invariantly by their element and value types (D-326, D-463, R-98), so two structs
/// of the same fields but different names do not match. <c>fn(int[]): int</c> is refused for
/// <c>fn(float[]): int</c>, <c>fn(A): int</c> for <c>fn(B): int</c>, <c>(fn(int): int)[]</c>
/// for <c>(fn(float): float)[]</c> and <c>map&lt;string, fn(int): int&gt;</c> for
/// <c>map&lt;string, fn(float): float&gt;</c>, and a function read out of an array or a map
/// carries its element's function type.
/// </summary>
public sealed class TypeCheckerFunctionTypeIdentityTests {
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

    private const string Structs = """
        type A { x: int }
        type B { y: string }

        """;

    // -----------------------------------------------------------------------
    // An array in a function type's position
    // -----------------------------------------------------------------------

    [Fact]
    public void ArrayParameter_IntArrayForFloatArray_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(int[]): int): void {
                h: fn(float[]): int := g
            }
            """, "E0001", 2, 28);

    [Fact]
    public void ArrayParameter_FloatArrayForIntArray_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(float[]): int): void {
                h: fn(int[]): int := g
            }
            """, "E0001", 2, 26);

    [Fact]
    public void ArrayReturn_IntArrayForFloatArray_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(): int[]): void {
                h: fn(): float[] := g
            }
            """, "E0001", 2, 25);

    [Fact]
    public void ArrayParameter_NestedArrayElementDiffers_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(int[][]): int): void {
                h: fn(float[][]): int := g
            }
            """, "E0001", 2, 30);

    [Fact]
    public void ArrayParameter_StructElementDiffers_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(g: fn(A[]): int): void {
                h: fn(B[]): int := g
            }
            """, "E0001", 4, 24);

    [Fact]
    public void ArrayParameter_NullableArrayForArray_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(int[]?): int): void {
                h: fn(int[]): int := g
            }
            """, "E0001", 2, 26);

    [Fact]
    public void ArrayParameter_ArgumentToFunctionParameter_IsE0004() =>
        AssertSingleError("""
            fn take(f: fn(float[]): int): int {
                return f([2.5])
            }
            fn use(g: fn(int[]): int): int {
                return take(g)
            }
            """, "E0004", 5, 17);

    [Fact]
    public void ArrayReturn_ReturnedFunction_IsE0005() =>
        AssertSingleError("""
            fn use(g: fn(): int[]): fn(): float[] {
                return g
            }
            """, "E0005", 2, 12);

    [Fact]
    public void ArrayParameter_SameElementType_IsAccepted() =>
        AssertNoErrors("""
            fn use(g: fn(int[]): int): int {
                h: fn(int[]): int := g
                return h([1, 2])
            }
            """);

    // -----------------------------------------------------------------------
    // A struct in a function type's position
    // -----------------------------------------------------------------------

    [Fact]
    public void StructParameter_DifferentNamedTypes_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(g: fn(A): int): void {
                h: fn(B): int := g
            }
            """, "E0001", 4, 22);

    [Fact]
    public void StructParameter_ReverseDirection_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(g: fn(B): int): void {
                h: fn(A): int := g
            }
            """, "E0001", 4, 22);

    [Fact]
    public void StructReturn_DifferentNamedTypes_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(g: fn(): A): void {
                h: fn(): B := g
            }
            """, "E0001", 4, 19);

    [Fact]
    public void StructParameter_StructForInt_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(g: fn(A): int): void {
                h: fn(int): int := g
            }
            """, "E0001", 4, 24);

    [Fact]
    public void StructParameter_NullableStructForStruct_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(g: fn(A?): int): void {
                h: fn(A): int := g
            }
            """, "E0001", 4, 22);

    [Fact]
    public void StructParameter_ErrorSubtypeForRoot_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(IoError): int): void {
                h: fn(GrobError): int := g
            }
            """, "E0001", 2, 30);

    [Fact]
    public void StructParameter_ArgumentToFunctionParameter_IsE0004() =>
        AssertSingleError(Structs + """
            fn take(f: fn(B): int): int {
                return f(B { y: "s" })
            }
            fn use(g: fn(A): int): int {
                return take(g)
            }
            """, "E0004", 7, 17);

    [Fact]
    public void StructParameter_SameNamedType_IsAccepted() =>
        AssertNoErrors(Structs + """
            fn use(g: fn(A): int): int {
                h: fn(A): int := g
                return h(A { x: 1 })
            }
            """);

    [Fact]
    public void StructReturn_CallThroughFunctionValue_ResolvesTheField() =>
        AssertNoErrors(Structs + """
            fn use(g: fn(): A): int {
                return g().x
            }
            """);

    [Fact]
    public void StructReturn_CallThroughFunctionValue_UnknownFieldIsE1002() =>
        AssertSingleError(Structs + """
            fn use(g: fn(): A): int {
                return g().nope
            }
            """, "E1002", 4, 12);

    [Fact]
    public void StructParameter_CallWithDifferentStruct_IsE0004() =>
        AssertSingleError(Structs + """
            fn use(g: fn(A): int): int {
                return g(B { y: "s" })
            }
            """, "E0004", 4, 14);

    [Fact]
    public void StructParameter_CallWithInt_IsE0004() =>
        AssertSingleError(Structs + """
            fn use(g: fn(A): int): int {
                return g(1)
            }
            """, "E0004", 4, 14);

    [Fact]
    public void MapParameter_CallWithDifferentValueType_IsE0004() =>
        AssertSingleError("""
            fn use(g: fn(map<string, int>): int, m: map<string, string>): int {
                return g(m)
            }
            """, "E0004", 2, 14);

    [Fact]
    public void MapParameter_CallWithSameValueType_IsAccepted() =>
        AssertNoErrors("""
            fn use(g: fn(map<string, int>): int, m: map<string, int>): int {
                return g(m)
            }
            """);

    [Fact]
    public void ArrayParameter_CallWithDifferentElementType_IsE0004() =>
        AssertSingleError("""
            fn use(g: fn(int[]): int): int {
                return g([2.5])
            }
            """, "E0004", 2, 14);

    // -----------------------------------------------------------------------
    // A map in a function type's position
    // -----------------------------------------------------------------------

    [Fact]
    public void MapParameter_IntValueForFloatValue_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(map<string, int>): int): void {
                h: fn(map<string, float>): int := g
            }
            """, "E0001", 2, 39);

    [Fact]
    public void MapParameter_SameValueType_IsAccepted() =>
        AssertNoErrors("""
            fn use(g: fn(map<string, int>): int): void {
                h: fn(map<string, int>): int := g
            }
            """);

    // -----------------------------------------------------------------------
    // An array of functions
    // -----------------------------------------------------------------------

    [Fact]
    public void ArrayOfFunctions_IntFunctionsForFloatFunctions_IsE0001() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            hs: (fn(float): float)[] := fs
            """, "E0001", 2, 29);

    [Fact]
    public void ArrayOfFunctions_FloatFunctionsForIntFunctions_IsE0001() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            hs: (fn(int): int)[] := fs
            """, "E0001", 2, 25);

    [Fact]
    public void ArrayOfFunctions_LiteralOfMismatchedFunction_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            fs: (fn(float): float)[] := [g]
            """, "E0001", 2, 29);

    [Fact]
    public void ArrayOfFunctions_LiteralMixingShapes_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: fn(float): float := (n) => n * 2.0
            fs := [g, h]
            """, "E0001", 3, 11);

    [Fact]
    public void ArrayOfFunctions_InferredLambdaBesideTypedFunction_TakesItsShape() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            fs := [g, (n) => n * 2]
            h: fn(float): float := fs[1]
            """, "E0001", 3, 24);

    // -----------------------------------------------------------------------
    // An array of arrays of functions: the inner arrays' shapes combine as the
    // elements of one array do, in any order
    // -----------------------------------------------------------------------

    private const string IntAndFloatFunctions = """
        g: fn(int): int := (n) => n + 1
        h: fn(float): float := (n) => n * 2.0

        """;

    /// <summary>
    /// The inner arrays' function shapes combine whatever their order, so an inferred
    /// lambda's array first, or an empty one, no longer lets a later inner array through
    /// unchecked; the conflict is reported once, at the inner array that brings it.
    /// </summary>
    [Theory]
    [InlineData("[[g], [h]]", 14)]
    [InlineData("[[h], [g]]", 14)]
    [InlineData("[[(n) => n], [g], [h]]", 26)]
    [InlineData("[[(n) => n], [h], [g]]", 26)]
    [InlineData("[[h], [(n) => n], [g]]", 26)]
    [InlineData("[[], [g], [h]]", 18)]
    [InlineData("[[[(n) => n]], [[g]], [[h]]]", 30)]
    public void NestedArrayOfFunctions_ConflictingInnerShapes_IsOneE0001InAnyOrder(string literal, int column) =>
        AssertSingleError(IntAndFloatFunctions + $"fss := {literal}\n", "E0001", 3, column);

    [Theory]
    [InlineData("[[g], [g]]")]
    [InlineData("[[(n) => n], [g]]")]
    [InlineData("[[g], [(n) => n]]")]
    [InlineData("[[], [g]]")]
    public void NestedArrayOfFunctions_AgreeingInnerShapes_BindsToTheirFunctionType(string literal) =>
        AssertNoErrors(IntAndFloatFunctions + $"""
            fss := {literal}
            k: (fn(int): int)[][] := fss
            print(k[0][0](3))
            """);

    // An inner array holding an untracked function leaves the literal untracked, as an
    // untracked element leaves one array, in either order.
    [Theory]
    [InlineData("[[box.op], [g]]")]
    [InlineData("[[g], [box.op]]")]
    public void NestedArrayOfFunctions_UntrackedInnerArrayBesideATypedOne_LeavesTheLiteralUntracked(string literal) =>
        AssertNoErrors(IntAndFloatFunctions + $$"""
            box := #{ op: (s) => s + "!" }
            fss: (fn(float): float)[][] := {{literal}}
            """);

    // The untracked inner array publishes no shape, but the shapes on either side of it are
    // still compared, as an untracked element between two typed ones is in one array.
    [Theory]
    [InlineData("[[g], [box.op], [h]]")]
    [InlineData("[[box.op], [g], [h]]")]
    public void NestedArrayOfFunctions_UntrackedInnerArrayBetweenConflictingOnes_IsStillE0001(string literal) =>
        AssertSingleError(IntAndFloatFunctions + $$"""
            box := #{ op: (s) => s + "!" }
            fss := {{literal}}
            """, "E0001", 4, 24);

    [Theory]
    [InlineData("[[(n) => n], [g]]")]
    [InlineData("[[], [g]]")]
    public void NestedArrayOfFunctions_CombinedShape_IsRefusedForAnotherFunctionType(string literal) =>
        AssertSingleError(IntAndFloatFunctions + $"""
            fss := {literal}
            k: (fn(float): float)[][] := fss
            """, "E0001", 4, 30);

    // An inner array whose element is of unknown type gives no constraint, so the inner arrays
    // on either side of it are still compared, whichever comes first (#281 review).
    [Theory]
    [InlineData("[[u], [g], [h]]", 23)]
    [InlineData("[[g], [u], [h]]", 23)]
    [InlineData("[[g], [h], [u]]", 18)]
    public void NestedArrayOfFunctions_UnknownInnerArrayBesideConflictingOnes_IsOneE0001InAnyOrder(string literal, int column) =>
        AssertSingleError(IntAndFloatFunctions + $$"""
            mk := (u) => {
                fss := {{literal}}
                return 1
            }
            """, "E0001", 4, column);

    // An inner array of the function a later one conflicts with is compared through any
    // depth, even where an untracked inner array beside it leaves it publishing no shape.
    [Theory]
    [InlineData("[[[g], [box.op]], [[h]]]", 26)]
    [InlineData("[[[box.op], [g]], [[h]]]", 26)]
    [InlineData("[([[g], [box.op]]), [[h]]]", 28)]
    public void NestedArrayOfFunctions_UntrackedSiblingTwoLevelsDown_IsStillE0001(string literal, int column) =>
        AssertSingleError(IntAndFloatFunctions + $$"""
            box := #{ op: (s) => s + "!" }
            fss := {{literal}}
            """, "E0001", 4, column);

    /// <summary>
    /// An array of unknown contents, a method's result, is not known to be empty, so it gives
    /// no constraint and takes no sibling's shape: the literal publishes none, and a call
    /// through any element, or through any reader of the literal, is unchecked (#281 review).
    /// </summary>
    [Theory]
    [InlineData("print(fss[0][0](2.5))")]
    [InlineData("print(fss[1][0](2.5))")]
    [InlineData("print(fss.first()[0](2.5))")]
    [InlineData("print(fss.filter((r) => true)[0][0](2.5))")]
    [InlineData("for row in fss { print(row[0](2.5)) }")]
    [InlineData("k: (fn(float): float)[][] := fss")]
    public void NestedArrayOfFunctions_InnerArrayOfUnknownContents_PublishesNoShape(string reader) =>
        AssertNoErrors(IntAndFloatFunctions + $"""
            fss := [[h].filter((f) => true), [g]]
            {reader}
            """);

    // A binding of an array of empty arrays may have been filled since, so it does not take a
    // sibling's shape as an empty literal does.
    [Fact]
    public void NestedArrayOfFunctions_BoundArrayOfEmptyArrays_TakesNoSiblingShape() =>
        AssertNoErrors(IntAndFloatFunctions + """
            ee := [[]]
            fss := [ee, [[g]]]
            print(fss[0][0][0](2.5))
            """);

    // A bound inner array of functions gives the shape it was checked for, as a constraint and
    // as the published shape.
    [Fact]
    public void NestedArrayOfFunctions_BoundInnerArrayBesideAConflictingOne_IsE0001() =>
        AssertSingleError(IntAndFloatFunctions + """
            gs := [g]
            fss := [gs, [h]]
            """, "E0001", 4, 13);

    [Fact]
    public void NestedArrayOfFunctions_BoundInnerArrayBesideAnAgreeingOne_PublishesItsShape() =>
        AssertSingleError(IntAndFloatFunctions + """
            gs := [g]
            fss := [[g], gs]
            print(fss[1][0](2.5))
            """, "E0004", 5, 17);

    // A nullable function element publishes its shape as a function element does.
    [Fact]
    public void ArrayOfNullableFunctions_ElementRead_CarriesTheShape() =>
        AssertSingleError(IntAndFloatFunctions + """
            f: (fn(int): int)? := g
            fs := [f]
            k: (fn(float): float)? := fs[0]
            """, "E0001", 5, 27);

    [Fact]
    public void NestedArrayOfFunctions_EmptyInnerArraysTwoLevelsDown_TakeTheSiblingShape() =>
        AssertSingleError(IntAndFloatFunctions + """
            fss := [[[]], [[g]]]
            print(fss[0][0][0](2.5))
            """, "E0004", 4, 20);

    // After an element of unknown type the flat kinds are not compared, so an array and a
    // function element are not compared as constraints either.
    [Theory]
    [InlineData("[u, [g], h]")]
    [InlineData("[[g], u, h]")]
    [InlineData("[h, u, [g]]")]
    public void ArrayLiteral_UnknownElementBeforeMixedKinds_IsAccepted(string literal) =>
        AssertNoErrors(IntAndFloatFunctions + $$"""
            mk := (u) => {
                fss := {{literal}}
                return 1
            }
            """);

    /// <summary>
    /// The measured program: the conflict is reported at the inner array that brings it, and
    /// the annotation is refused for the shape the elements before it combined to, as an
    /// annotated array of functions with conflicting elements already is.
    /// </summary>
    [Fact]
    public void NestedArrayOfFunctions_AnnotatedLiteralWithAConflict_IsRefusedAtTheInnerArray() {
        (_, DiagnosticBag bag) = TypeCheckSource(IntAndFloatFunctions + """
            fss: (fn(float): float)[][] := [[(n) => n], [g], [h]]
            print(fss[1][0](2.5))
            """);
        Assert.Collection(bag.Errors,
            d => {
                Assert.Equal("E0001", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(50, d.Range.Start.Column);
            },
            d => {
                Assert.Equal("E0001", d.Code);
                Assert.Equal(3, d.Range.Start.Line);
                Assert.Equal(32, d.Range.Start.Column);
            });
    }

    /// <summary>
    /// An element whose shape is not tracked was never checked against a typed element's
    /// shape, so the array claims none: a call through any element is unchecked, as it is
    /// for an array of untracked functions alone.
    /// </summary>
    [Theory]
    [InlineData("[box.op, g]")]
    [InlineData("[g, box.op]")]
    public void ArrayOfFunctions_UntrackedElementBesideTypedOne_LeavesTheArrayUntracked(string literal) =>
        AssertNoErrors($$"""
            box := #{ op: (s) => s + "!" }
            g: fn(int): int := (n) => n + 1
            fs := {{literal}}
            print(fs[0](2.5))
            """);

    [Fact]
    public void ArrayOfFunctions_LiteralOfUntrackedFunction_IsAccepted() =>
        AssertNoErrors("""
            box := #{ op: (n) => n + 1 }
            fs: (fn(float): float)[] := [box.op]
            """);

    [Fact]
    public void ArrayOfFunctions_LiteralOfInferredLambda_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            print(fs[0](2.5))
            """);

    [Fact]
    public void ArrayOfFunctions_EmptyLiteral_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(int): int)[] := []
            """);

    [Fact]
    public void ArrayOfFunctions_ElementBoundToItsFunctionType_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            h: fn(float): float := fs[0]
            print(h(2.5))
            """);

    [Fact]
    public void ArrayOfFunctions_ElementBoundToAnotherFunctionType_IsE0001() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            h: fn(float): float := fs[0]
            """, "E0001", 2, 24);

    [Fact]
    public void ArrayOfFunctions_InferredLocalFromElement_KeepsTheShape() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            g := fs[0]
            h: fn(float): float := g
            """, "E0001", 3, 24);

    [Fact]
    public void ArrayOfFunctions_CallThroughElementWithWrongArgument_IsE0004() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            print(fs[0](2.5))
            """, "E0004", 2, 13);

    [Fact]
    public void ArrayOfFunctions_CallThroughElementWithWrongCount_IsE0003() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            print(fs[0](1, 2))
            """, "E0003", 2, 7);

    [Fact]
    public void ArrayOfFunctions_CallThroughElementResult_TypesTheResult() =>
        AssertNoErrors("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            n: int := fs[0](1)
            """);

    [Fact]
    public void ArrayOfFunctions_IndexAssignmentOfMismatchedFunction_IsE0001() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            g: fn(int): int := (n) => n + 1
            fs[0] = g
            """, "E0001", 3, 9);

    [Fact]
    public void ArrayOfFunctions_AppendOfMismatchedFunction_IsE0004() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            g: fn(int): int := (n) => n + 1
            fs.append(g)
            """, "E0004", 3, 11);

    [Fact]
    public void ArrayOfFunctions_InsertOfMismatchedFunction_IsE0004() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            g: fn(int): int := (n) => n + 1
            fs.insert(0, g)
            """, "E0004", 3, 14);

    /// <summary>
    /// A value whose function shape is not tracked, a native held as a value or an
    /// anonymous struct's field, is stored by its flat kind, as it was before arrays of
    /// functions carried a shape and as a literal of it is.
    /// </summary>
    [Fact]
    public void ArrayOfFunctions_StoringAnUntrackedFunction_ComparesTheFlatKind() =>
        AssertNoErrors("""
            box := #{ op: (n) => n + 1.0 }
            fs: (fn(float): float)[] := []
            fs.append(math.sqrt)
            fs.insert(0, box.op)
            fs[0] = math.sqrt
            print(fs.contains(box.op))
            """);

    [Fact]
    public void MapOfFunctions_StoringAnUntrackedFunction_ComparesTheFlatKind() =>
        AssertNoErrors("""
            fn use(m: map<string, fn(float): float>): void {
                m.set("k", math.sqrt)
                m["j"] = math.sqrt
            }
            """);

    [Fact]
    public void ArrayOfFunctions_StoringANonFunction_IsE0004() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := []
            fs.append(1)
            """, "E0004", 2, 11);

    [Fact]
    public void ArrayOfFunctions_ContainsOfMismatchedFunction_IsE0004() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            g: fn(int): int := (n) => n + 1
            print(fs.contains(g))
            """, "E0004", 3, 19);

    [Fact]
    public void ArrayOfFunctions_AppendOfMatchingFunction_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            g: fn(float): float := (n) => n + 1.0
            fs.append(g)
            fs.append((n) => n / 2.0)
            fs[0] = g
            """);

    [Fact]
    public void ArrayOfFunctions_ForInItemCarriesTheShape_IsE0004OnAWrongArgument() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            for f in fs {
                print(f(2.5))
            }
            """, "E0004", 3, 13);

    [Fact]
    public void ArrayOfFunctions_ForInIndexFormItemCarriesTheShape() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            for i, f in fs {
                h: fn(float): float := f
            }
            """, "E0001", 3, 28);

    [Fact]
    public void ArrayOfFunctions_ForInMatchingCall_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            for f in fs {
                print(f(2.5))
            }
            """);

    [Fact]
    public void ArrayOfFunctions_FirstCarriesTheShape() =>
        AssertSingleError("""
            fs: (fn(int): int)[] := [(n) => n + 1]
            h: (fn(float): float)? := fs.first()
            """, "E0001", 2, 27);

    [Fact]
    public void ArrayOfFunctions_LastBoundToItsShape_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            h: (fn(float): float)? := fs.last()
            """);

    [Fact]
    public void ArrayOfFunctions_FilterResultBoundToTheSameShape_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            hs: (fn(float): float)[] := fs.filter((f) => true)
            """);

    [Fact]
    public void ArrayOfFunctions_NestedArraysCompared_IsE0001() =>
        AssertSingleError("""
            fn use(fss: (fn(int): int)[][]): void {
                hss: (fn(float): float)[][] := fss
            }
            """, "E0001", 2, 36);

    [Fact]
    public void ArrayOfFunctions_NestedElementCarriesTheShape() =>
        AssertSingleError("""
            fn use(fss: (fn(int): int)[][]): void {
                h: fn(float): float := fss[0][0]
            }
            """, "E0001", 2, 28);

    [Fact]
    public void ArrayOfFunctions_NestedElementBoundToItsShape_IsAccepted() =>
        AssertNoErrors("""
            fn use(fss: (fn(int): int)[][]): int {
                h: fn(int): int := fss[0][0]
                return h(1)
            }
            """);

    [Fact]
    public void ArrayOfFunctions_NullableArraysCompared_IsE0001() =>
        AssertSingleError("""
            fn use(fs: (fn(int): int)[]?): void {
                hs: (fn(float): float)[]? := fs
            }
            """, "E0001", 2, 34);

    [Fact]
    public void ArrayOfFunctions_UnwrappedNullableArrayElementCarriesTheShape() =>
        AssertSingleError("""
            fn use(fs: (fn(int): int)[]?): void {
                h: fn(float): float := (fs ?? [])[0]
            }
            """, "E0001", 2, 28);

    [Fact]
    public void ArrayOfFunctions_FunctionReturningOne_ResultCompared() =>
        AssertSingleError("""
            fn mk(): (fn(int): int)[] {
                return [(n) => n + 1]
            }
            hs: (fn(float): float)[] := mk()
            """, "E0001", 4, 29);

    [Fact]
    public void ArrayOfFunctions_FunctionReturningOne_ElementCarriesTheShape() =>
        AssertSingleError("""
            fn mk(): (fn(int): int)[] {
                return [(n) => n + 1]
            }
            h: fn(float): float := mk()[0]
            """, "E0001", 4, 24);

    [Fact]
    public void ArrayOfFunctions_FunctionTypeReturningOne_ResultCompared() =>
        AssertSingleError("""
            fn use(g: fn(): (fn(int): int)[]): void {
                hs: (fn(float): float)[] := g()
            }
            """, "E0001", 2, 33);

    [Fact]
    public void ArrayOfFunctions_AsFunctionTypeReturn_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(): (fn(int): int)[]): void {
                h: fn(): (fn(float): float)[] := g
            }
            """, "E0001", 2, 38);

    [Fact]
    public void ArrayOfFunctions_AsFunctionTypeReturn_SameShape_IsAccepted() =>
        AssertNoErrors("""
            fn use(g: fn(): (fn(int): int)[]): int {
                h: fn(): (fn(int): int)[] := g
                return h()[0](1)
            }
            """);

    [Fact]
    public void ArrayOfFunctions_PassedToParameter_IsE0004() =>
        AssertSingleError("""
            fn take(hs: (fn(float): float)[]): void {
            }
            fs: (fn(int): int)[] := [(n) => n + 1]
            take(fs)
            """, "E0004", 4, 6);

    [Fact]
    public void ArrayOfFunctions_StructField_ConstructionCompared() =>
        AssertSingleError("""
            type T { fs: (fn(int): int)[] }
            hs: (fn(float): float)[] := [(n) => n * 2.0]
            t := T { fs: hs }
            """, "E0001", 3, 14);

    [Fact]
    public void ArrayOfFunctions_StructField_SameShape_IsAccepted() =>
        AssertNoErrors("""
            type T { fs: (fn(int): int)[] }
            hs: (fn(int): int)[] := [(n) => n + 1]
            t := T { fs: hs }
            """);

    [Fact]
    public void ArrayOfFunctions_TernaryOfMismatchedArrays_IsE0002() =>
        AssertSingleError("""
            fn use(fs: (fn(int): int)[], hs: (fn(float): float)[], c: bool): void {
                k := c ? fs : hs
            }
            """, "E0002", 2, 10);

    // -----------------------------------------------------------------------
    // A map of functions, by annotation (a map literal's type arguments do not
    // parse a function type)
    // -----------------------------------------------------------------------

    [Fact]
    public void MapOfFunctions_IntFunctionsForFloatFunctions_IsE0001() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>): void {
                k: map<string, fn(float): float> := m
            }
            """, "E0001", 2, 41);

    [Fact]
    public void MapOfFunctions_FloatFunctionsForIntFunctions_IsE0001() =>
        AssertSingleError("""
            fn use(m: map<string, fn(float): float>): void {
                k: map<string, fn(int): int> := m
            }
            """, "E0001", 2, 37);

    [Fact]
    public void MapOfFunctions_SameShape_IsAccepted() =>
        AssertNoErrors("""
            fn use(m: map<string, fn(int): int>): void {
                k: map<string, fn(int): int> := m
            }
            """);

    [Fact]
    public void MapOfFunctions_IndexCarriesTheShape() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>): void {
                h: (fn(float): float)? := m["k"]
            }
            """, "E0001", 2, 31);

    [Fact]
    public void MapOfFunctions_IndexBoundToItsShape_IsAccepted() =>
        AssertNoErrors("""
            fn use(m: map<string, fn(int): int>): void {
                h: (fn(int): int)? := m["k"]
                g: (fn(int): int)? := m.get("k")
            }
            """);

    [Fact]
    public void MapOfFunctions_GetCarriesTheShape() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>): void {
                h: (fn(float): float)? := m.get("k")
            }
            """, "E0001", 2, 31);

    [Fact]
    public void MapOfFunctions_ForInValueCarriesTheShape() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>): void {
                for k, v in m {
                    h: fn(float): float := v
                }
            }
            """, "E0001", 3, 32);

    [Fact]
    public void MapOfFunctions_ValuesCarryTheShape() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>): void {
                hs: (fn(float): float)[] := m.values
            }
            """, "E0001", 2, 33);

    [Fact]
    public void MapOfFunctions_SetOfMismatchedFunction_IsE0004() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>, g: fn(float): float): void {
                m.set("k", g)
            }
            """, "E0004", 2, 16);

    [Fact]
    public void MapOfFunctions_IndexAssignmentOfMismatchedFunction_IsE0001() =>
        AssertSingleError("""
            fn use(m: map<string, fn(int): int>, g: fn(float): float): void {
                m["k"] = g
            }
            """, "E0001", 2, 14);

    [Fact]
    public void MapOfFunctions_SetOfMatchingFunction_IsAccepted() =>
        AssertNoErrors("""
            fn use(m: map<string, fn(int): int>, g: fn(int): int): void {
                m.set("k", g)
                m["j"] = (n) => n * 2
            }
            """);

    [Fact]
    public void MapOfFunctions_InFunctionTypePosition_IsE0001() =>
        AssertSingleError("""
            fn use(g: fn(map<string, fn(int): int>): int): void {
                h: fn(map<string, fn(float): float>): int := g
            }
            """, "E0001", 2, 50);

    // -----------------------------------------------------------------------
    // A lambda's body keeps the value rules, identity included
    // -----------------------------------------------------------------------

    [Fact]
    public void LambdaReturningAnotherStruct_IsE0001() =>
        AssertSingleError(Structs + """
            g: fn(): A := () => B { y: "s" }
            """, "E0001", 3, 15);

    [Fact]
    public void LambdaReturningTheStruct_IsAccepted() =>
        AssertNoErrors(Structs + """
            g: fn(): A := () => A { x: 1 }
            print(g().x)
            """);

    [Fact]
    public void LambdaReturningAnAnonymousStructForANamedOne_IsE0001() =>
        AssertSingleError(Structs + """
            g: fn(): A := () => #{ x: 1 }
            """, "E0001", 3, 15);

    [Fact]
    public void LambdaReturningAnIntArrayForAFloatArray_IsE0001() =>
        AssertSingleError("""
            k: fn(): float[] := () => [1]
            """, "E0001", 1, 21);

    [Fact]
    public void LambdaReturningAMapOfAnotherValueType_IsE0001() =>
        AssertSingleError("""
            fn use(m: map<string, int>): void {
                k: fn(): map<string, float> := () => m
            }
            """, "E0001", 2, 36);

    [Fact]
    public void LambdaReturningAnErrorSubtypeForItsRoot_IsAccepted() =>
        AssertNoErrors("""
            g: fn(): GrobError := () => IoError { message: "m" }
            """);

    [Fact]
    public void BlockLambdaReturningAnotherStruct_IsE0001() =>
        AssertSingleError(Structs + """
            g: fn(): A := () => {
                return B { y: "s" }
            }
            """, "E0001", 3, 15);

    [Fact]
    public void BlockLambdaEndingInAnotherStruct_IsE0001() =>
        AssertSingleError(Structs + """
            g: fn(): A := () => {
                b := B { y: "s" }
                b
            }
            """, "E0001", 3, 15);

    [Fact]
    public void BlockLambdaReturningTheStructOrNil_IsAccepted() =>
        AssertNoErrors(Structs + """
            fn use(c: bool): void {
                g: fn(): A? := () => {
                    if (c) {
                        return nil
                    }
                    return A { x: 1 }
                }
            }
            """);

    /// <summary>
    /// A block ending in an <c>if</c> and <c>else</c> that both return has no final value
    /// of its own, so its result is the kind its returns agree on, not <c>nil</c>.
    /// </summary>
    [Fact]
    public void BlockLambdaEndingInIfElseReturningTheStruct_IsAccepted() =>
        AssertNoErrors(Structs + """
            fn use(c: bool): int {
                g: fn(): A := () => {
                    if (c) {
                        return A { x: 1 }
                    } else {
                        return A { x: 2 }
                    }
                }
                return g().x
            }
            """);

    [Fact]
    public void BlockLambdaEndingInIfElseReturningAnInt_IsAccepted() =>
        AssertNoErrors("""
            fn use(c: bool): int {
                g: fn(): int := () => {
                    if (c) {
                        return 1
                    } else {
                        return 2
                    }
                }
                return g()
            }
            """);

    [Fact]
    public void BlockLambdaEndingInIfElseReturningAnotherStruct_IsE0001() =>
        AssertSingleError(Structs + """
            fn use(c: bool): void {
                g: fn(): A := () => {
                    if (c) {
                        return B { y: "s" }
                    } else {
                        return B { y: "t" }
                    }
                }
            }
            """, "E0001", 4, 19);

    [Fact]
    public void BlockLambdaEndingInIfElseOfTwoKinds_KeepsTheBlockValue() =>
        AssertSingleError("""
            fn use(c: bool): void {
                g: fn(): int := () => {
                    if (c) {
                        return 1
                    } else {
                        return "s"
                    }
                }
            }
            """, "E0001", 2, 21);

    [Fact]
    public void BlockLambdaReturningAnArrayOrAnAnnotatedLocal_KeepsTheElementType() =>
        AssertSingleError("""
            fn use(c: bool): void {
                xs: int[] := [2]
                k: fn(): float[] := () => {
                    if (c) {
                        return [1]
                    }
                    return xs
                }
            }
            """, "E0001", 3, 25);

    /// <summary>
    /// Pins today's permissive outcome, which R-102 records and leaves undecided: returns of
    /// two struct types give the result no identity. When R-102 is decided this test changes
    /// with the checker, to the diagnostic or the combined type the decision gives.
    /// </summary>
    [Fact]
    public void BlockLambdaWhoseResultsDisagree_IsPermissiveUntilR102IsDecided() =>
        AssertNoErrors(Structs + """
            fn use(c: bool): void {
                g: fn(): A := () => {
                    if (c) {
                        return A { x: 1 }
                    }
                    return B { y: "s" }
                }
            }
            """);

    [Fact]
    public void LambdaReturningAnUntrackedArray_IsAccepted() =>
        AssertNoErrors("""
            k: fn(): float[] := () => [1.5, 2.5].filter((x) => true)
            """);

    [Fact]
    public void LambdaForABareArrayReturn_IsAccepted() =>
        AssertNoErrors("""
            k: fn(): array := () => [1]
            """);

    [Fact]
    public void LambdaReturningACallsMapOfAnotherValueType_IsE0001() =>
        // A call's map result carries its value type since D-464 (R-101), so the lambda's
        // result is compared as a map value is; it was accepted while the call carried none.
        AssertSingleError("""
            fn mk(): map<string, int> {
                return map<string, int>{}
            }
            k: fn(): map<string, float> := () => mk()
            """, "E0001", 4, 32);

    [Fact]
    public void LambdaReturningACallsMapOfTheSameValueType_IsAccepted() =>
        AssertNoErrors("""
            fn mk(): map<string, int> {
                return map<string, int>{}
            }
            k: fn(): map<string, int> := () => mk()
            """);

    [Fact]
    public void BareArrayPosition_IsPermissive() =>
        AssertNoErrors("""
            fn use(g: fn(array): int): void {
                h: fn(int[]): int := g
            }
            """);

    [Fact]
    public void BareMapPosition_IsPermissive() =>
        AssertNoErrors("""
            fn use(g: fn(map): int): void {
                h: fn(map<string, int>): int := g
            }
            """);

    [Fact]
    public void ForInOverAnUntrackedArray_IsPermissive() =>
        AssertNoErrors("""
            for f in [1, 2].filter((x) => x > 1) {
                print(f)
            }
            """);

    [Fact]
    public void ForInOverABareMap_IsPermissive() =>
        AssertNoErrors("""
            fn use(m: map): void {
                for k, v in m {
                    print(v)
                }
            }
            """);

    [Fact]
    public void ForInOverAnUnknownSubject_IsPermissive() =>
        AssertNoErrors("""
            xs := [[1], [2]]
            xs.each((row) => {
                for v in row {
                    print(v)
                }
            })
            """);

    /// <summary>
    /// A lambda returning an annotated binding takes the binding's identity only for the
    /// kind it has, so it combines with a function type of the same return.
    /// </summary>
    [Theory]
    [InlineData("int[]", "[1]")]
    [InlineData("int", "1")]
    [InlineData("map<string, int>", "map<string, int>{}")]
    public void TernaryOfLambdaReturningAnnotatedBindingAndTypedFunction_IsAccepted(string type, string value) =>
        AssertNoErrors($$"""
            fn use(g: fn(): {{type}}, c: bool): void {
                xs: {{type}} := {{value}}
                k := c ? (() => xs) : g
            }
            """);

    [Fact]
    public void LambdaReturningTheArray_IsAccepted() =>
        AssertNoErrors("""
            k: fn(): float[] := () => [1.5]
            """);

    // -----------------------------------------------------------------------
    // A cleared provenance keeps the identities (D-461's rule with D-463's identities)
    // -----------------------------------------------------------------------

    [Fact]
    public void Binding_ReassignedWithDeclaredReturn_KeepsTheReturnsStructIdentity() =>
        AssertSingleError(Structs + """
            fn id(f: fn(): A): fn(): A { return f }
            k := () => A { x: 1 }
            k = id(() => A { x: 2 })
            h: fn(): B := k
            """, "E0001", 6, 15);

    [Fact]
    public void Binding_ReassignedWithDeclaredReturn_KeepsTheReturnsArrayIdentity() =>
        AssertSingleError("""
            fn id(f: fn(): int[]): fn(): int[] { return f }
            k := () => [1]
            k = id(() => [2])
            h: fn(): float[] := k
            """, "E0001", 4, 21);

    [Fact]
    public void Binding_ReassignedWithNestedDeclaredReturn_KeepsTheNestedReturnsIdentity() =>
        AssertSingleError(Structs + """
            fn id(f: fn(): fn(): A): fn(): fn(): A { return f }
            k := () => () => A { x: 1 }
            k = id(() => () => A { x: 2 })
            h: fn(): fn(): B := k
            """, "E0001", 6, 21);

    [Fact]
    public void Binding_CombinedShapeReassignedWithDeclaredReturn_KeepsTheBoundsIdentity() =>
        AssertSingleError(Structs + """
            fn id(f: fn(int): A): fn(int): A { return f }
            c := true
            k := c ? (x) => x : (y) => A { x: 1 }
            k = id((z) => A { x: 2 })
            h: fn(int): B := k
            """, "E0001", 7, 18);
}
