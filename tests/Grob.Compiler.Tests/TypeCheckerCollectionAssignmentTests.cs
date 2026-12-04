using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>
/// An assignment to an array or map binding or field, a struct field's default and value,
/// a parameter's default, a map argument and a map return are compared by the array's
/// element type or the map's value type, as a binding's <c>:=</c> is (D-351, D-464, R-101),
/// and a call's map result carries its value type, so <c>use(make())</c> with
/// <c>make: fn(): map&lt;string, string&gt;</c> and <c>use: fn(map&lt;string, int&gt;): int</c>
/// is refused. <c>Unknown</c> stays permissive and an error already reported does not
/// cascade.
/// </summary>
public sealed class TypeCheckerCollectionAssignmentTests {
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
        type B { y: int }

        """;

    // -----------------------------------------------------------------------
    // An array assigned to a binding
    // -----------------------------------------------------------------------

    [Fact]
    public void ArrayBinding_StringArrayForIntArray_IsE0001() =>
        AssertSingleError("""
            xs: int[] := [1]
            xs = ["a"]
            """, "E0001", 2, 6);

    [Fact]
    public void ArrayBinding_InferredIntArrayReassignedStrings_IsE0001() =>
        AssertSingleError("""
            xs := [1]
            xs = ["a"]
            """, "E0001", 2, 6);

    [Fact]
    public void ArrayBinding_OtherBinding_IsE0001() =>
        AssertSingleError("""
            xs: int[] := [1]
            ys: string[] := ["a"]
            xs = ys
            """, "E0001", 3, 6);

    [Fact]
    public void ArrayBinding_CallResultOfAnotherElementType_IsE0001() =>
        AssertSingleError("""
            fn make(): string[] {
                return ["a"]
            }
            xs: int[] := [1]
            xs = make()
            """, "E0001", 5, 6);

    [Fact]
    public void ArrayBinding_StructArrayOfAnotherStruct_IsE0001() =>
        AssertSingleError(Structs + """
            xs: A[] := [A { x: 1 }]
            xs = [B { y: 1 }]
            """, "E0001", 4, 6);

    [Fact]
    public void ArrayBinding_NestedArrayElementDiffers_IsE0001() =>
        AssertSingleError("""
            xs: int[][] := [[1]]
            xs = [["a"]]
            """, "E0001", 2, 6);

    [Fact]
    public void ArrayBinding_NullableArrayReassignedOtherElement_IsE0001() =>
        AssertSingleError("""
            xs: int[]? := [1]
            xs = ["a"]
            """, "E0001", 2, 6);

    [Fact]
    public void ArrayParameter_ReassignedOtherElement_IsE0001() =>
        AssertSingleError("""
            fn f(xs: int[]): int {
                xs = ["a"]
                return 1
            }
            """, "E0001", 2, 10);

    [Fact]
    public void ArrayBinding_IntLiteralForFloatArray_IsE0001AsAnAnnotatedBindingIs() =>
        AssertSingleError("""
            xs: float[] := [1.5]
            xs = [1, 2]
            """, "E0001", 2, 6);

    [Fact]
    public void ArrayBinding_ErrorInLiteral_ReportsOnlyTheLiteral() {
        (_, DiagnosticBag bag) = TypeCheckSource("""
            xs: int[] := [1]
            xs = [1, "a"]
            """);
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0001", d.Code);
        Assert.Equal(2, d.Range.Start.Line);
        Assert.Equal(10, d.Range.Start.Column);
    }

    [Fact]
    public void ArrayBinding_LiteralOfMixedStructs_ReportsOnlyTheLiteral() =>
        // The second element is the cause: the literal's elements name two structs. The
        // assignment is not reported again against A[] (D-464).
        AssertSingleError(Structs + """
            xs: A[] := [A { x: 0 }]
            xs = [B { y: 1 }, A { x: 2 }]
            """, "E0001", 4, 19);

    [Fact]
    public void ArrayBinding_AnnotatedInitialiserOfMixedStructs_ReportsOnlyTheLiteral() =>
        AssertSingleError(Structs + """
            xs: A[] := [B { y: 1 }, A { x: 2 }]
            """, "E0001", 3, 25);

    [Fact]
    public void ArrayBinding_LiteralOfMixedNestedArrays_ReportsOnlyTheLiteral() =>
        AssertSingleError("""
            xs: int[][] := [[1]]
            xs = [[1], ["a"]]
            """, "E0001", 2, 12);

    [Fact]
    public void ArrayBinding_ErrorInAnnotatedInitialiser_ReportsOnlyTheLiteral() {
        (_, DiagnosticBag bag) = TypeCheckSource("""xs: int[] := [1, "a"]""");
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal("E0001", d.Code);
        Assert.Equal(1, d.Range.Start.Line);
        Assert.Equal(18, d.Range.Start.Column);
    }

    // -----------------------------------------------------------------------
    // An array of functions assigned to a binding
    // -----------------------------------------------------------------------

    [Fact]
    public void FunctionArrayBinding_ArrayOfAnotherShape_IsE0001() =>
        AssertSingleError("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            gs: (fn(int): int)[] := [(n) => n + 1]
            fs = gs
            """, "E0001", 3, 6);

    [Fact]
    public void FunctionArrayBinding_LiteralOfAnotherShape_IsE0001() =>
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            fs = [g]
            """, "E0001", 3, 6);

    // -----------------------------------------------------------------------
    // A map assigned to a binding
    // -----------------------------------------------------------------------

    [Fact]
    public void MapBinding_StringValuesForIntValues_IsE0001() =>
        AssertSingleError("""
            m: map<string, int> := map<string, int>{ "k": 1 }
            m = map<string, string>{ "k": "a" }
            """, "E0001", 2, 5);

    [Fact]
    public void MapBinding_OtherBinding_IsE0001() =>
        AssertSingleError("""
            m: map<string, int> := map<string, int>{ "k": 1 }
            n: map<string, string> := map<string, string>{ "k": "a" }
            m = n
            """, "E0001", 3, 5);

    [Fact]
    public void MapBinding_InferredFromLiteralThenOtherValues_IsE0001() =>
        AssertSingleError("""
            m := map<string, int>{ "k": 1 }
            m = map<string, string>{ "k": "a" }
            """, "E0001", 2, 5);

    [Fact]
    public void MapBinding_NestedArrayValueDiffers_IsE0001() =>
        AssertSingleError("""
            m: map<string, int[]> := map<string, int[]>{}
            m = map<string, string[]>{}
            """, "E0001", 2, 5);

    [Fact]
    public void MapBinding_StructValueDiffers_IsE0001() =>
        AssertSingleError(Structs + """
            m: map<string, A> := map<string, A>{}
            m = map<string, B>{}
            """, "E0001", 4, 5);

    [Fact]
    public void MapParameter_ReassignedOtherValues_IsE0001() =>
        AssertSingleError("""
            fn f(m: map<string, int>): int {
                m = map<string, string>{ "k": "a" }
                return 1
            }
            """, "E0001", 2, 9);

    // -----------------------------------------------------------------------
    // A struct field assigned, constructed and defaulted
    // -----------------------------------------------------------------------

    [Fact]
    public void ArrayField_AssignedOtherElementType_IsE0001() =>
        AssertSingleError("""
            type T { xs: int[] }
            t := T { xs: [1] }
            t.xs = ["a"]
            """, "E0001", 3, 8);

    [Fact]
    public void ArrayField_DefaultOfOtherElementType_IsE0001() =>
        AssertSingleError("""
            type T {
                xs: int[] = ["a"]
            }
            """, "E0001", 2, 17);

    [Fact]
    public void ArrayField_ConstructedWithOtherElementType_IsE0001() =>
        AssertSingleError("""
            type T { xs: int[] }
            t := T { xs: ["a"] }
            """, "E0001", 2, 14);

    [Fact]
    public void ArrayField_DefaultAlreadyInError_ReportsOnlyTheCause() =>
        AssertSingleError("""
            type T {
                xs: int[] = missing
            }
            """, "E1001", 2, 17);

    [Fact]
    public void MapField_AssignedOtherValueType_IsE0001() =>
        AssertSingleError("""
            type T { m: map<string, int> }
            t := T { m: map<string, int>{ "k": 1 } }
            t.m = map<string, string>{ "k": "a" }
            """, "E0001", 3, 7);

    [Fact]
    public void MapField_DefaultOfOtherValueType_IsE0001() =>
        AssertSingleError("""
            type T {
                m: map<string, int> = map<string, string>{ "k": "a" }
            }
            """, "E0001", 2, 27);

    [Fact]
    public void MapField_ConstructedWithOtherValueType_IsE0001() =>
        AssertSingleError("""
            type T { m: map<string, int> }
            t := T { m: map<string, string>{ "k": "a" } }
            """, "E0001", 2, 13);

    [Fact]
    public void FunctionArrayField_AssignedAnotherShape_IsE0001() =>
        AssertSingleError("""
            type T { fs: (fn(float): float)[] }
            gs: (fn(int): int)[] := [(n) => n + 1]
            t := T { fs: [(n) => n * 2.0] }
            t.fs = gs
            """, "E0001", 4, 8);

    // -----------------------------------------------------------------------
    // A map argument, a parameter default and a map return
    // -----------------------------------------------------------------------

    [Fact]
    public void MapArgument_OtherValueType_IsE0004() =>
        AssertSingleError("""
            fn f(m: map<string, int>): int {
                return 1
            }
            y := f(map<string, string>{ "k": "a" })
            """, "E0004", 4, 8);

    [Fact]
    public void MapArgument_OtherBinding_IsE0004() =>
        AssertSingleError("""
            fn f(m: map<string, int>): int {
                return 1
            }
            n: map<string, string> := map<string, string>{}
            y := f(n)
            """, "E0004", 5, 8);

    [Fact]
    public void MapArgument_StructValueDiffers_IsE0004() =>
        AssertSingleError(Structs + """
            fn f(m: map<string, A>): int {
                return 1
            }
            y := f(map<string, B>{})
            """, "E0004", 6, 8);

    [Fact]
    public void MapParameterDefault_OtherValueType_IsE0004() =>
        AssertSingleError("""
            fn f(m: map<string, int> = map<string, string>{}): int {
                return 1
            }
            """, "E0004", 1, 28);

    [Fact]
    public void MapReturn_OtherValueType_IsE0005() =>
        AssertSingleError("""
            fn make(): map<string, int> {
                return map<string, string>{ "k": "a" }
            }
            """, "E0005", 2, 12);

    // -----------------------------------------------------------------------
    // A call's map result carries its value type
    // -----------------------------------------------------------------------

    [Fact]
    public void CallResult_DirectCallMapOfOtherValuesToDeclaredFunction_IsE0004() =>
        AssertSingleError("""
            fn make(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            fn use(m: map<string, int>): int {
                return 1
            }
            y := use(make())
            """, "E0004", 7, 10);

    [Fact]
    public void CallResult_FunctionValueMapOfOtherValuesToFunctionValue_IsE0004() =>
        AssertSingleError("""
            make: fn(): map<string, string> := () => map<string, string>{ "k": "a" }
            use: fn(map<string, int>): int := (m) => 1
            y := use(make())
            """, "E0004", 3, 10);

    [Fact]
    public void CallResult_MapOfOtherValuesAssignedToBinding_IsE0001() =>
        AssertSingleError("""
            fn make(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            m: map<string, int> := map<string, int>{}
            m = make()
            """, "E0001", 5, 5);

    [Fact]
    public void CallResult_MapOfOtherValuesBoundToAnnotation_IsE0001() =>
        AssertSingleError("""
            fn make(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            m: map<string, int> := make()
            """, "E0001", 4, 24);

    [Fact]
    public void CallResult_IndexReadOfMapResult_IsTypedFromItsValues() =>
        // A call's map result types an index read as its value type, nullable: a string
        // here, which is not an int.
        AssertSingleError("""
            fn make(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            n: int? := make()["k"]
            """, "E0001", 4, 12);

    [Fact]
    public void GlobalFromACall_FunctionDeclaredAboveReturnsItAsAnotherMap_IsE0005() =>
        // Phase 1.5 gives `g` the value type its call's declared return carries, so a function
        // declared above it is checked against its own return type, not accepted for want of
        // a descriptor, and the call's result is not trusted for a map the function does not
        // return (CodeRabbit, D-464).
        AssertSingleError("""
            fn strings(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            fn wrong(): map<string, int> {
                return g
            }
            g := strings()
            """, "E0005", 5, 12);

    [Fact]
    public void GlobalAliasOfACall_FunctionDeclaredAboveReturnsItAsAnotherMap_IsE0005() =>
        // `alias := g` keeps the descriptor `g` has by the time it is resolved (CodeRabbit).
        AssertSingleError("""
            fn strings(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            fn wrong(): map<string, int> {
                return alias
            }
            g := strings()
            alias := g
            """, "E0005", 5, 12);

    [Fact]
    public void GlobalAliasOfAMapLiteral_FunctionDeclaredAboveReturnsItAsAnotherMap_IsE0005() =>
        AssertSingleError("""
            fn wrong(): map<string, int> {
                return alias
            }
            g := map<string, string>{ "k": "a" }
            alias := g
            """, "E0005", 2, 12);

    [Fact]
    public void GlobalAliasOfAMap_FunctionDeclaredAboveReturnsItAsTheSameMap_IsAccepted() =>
        AssertNoErrors("""
            fn same(): map<string, string> {
                return alias
            }
            g := map<string, string>{ "k": "a" }
            alias := g
            """);

    [Fact]
    public void ArrayBinding_LiteralOfFunctionsOfTwoShapes_ReportsOnlyTheLiteral() =>
        // The conflict is at `h`; the assignment is not reported again against the array of
        // `fn(float): float` (D-464).
        AssertSingleError("""
            g: fn(int): int := (n) => n + 1
            h: fn(float): float := (n) => n * 2.0
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            fs = [g, h]
            """, "E0001", 4, 10);

    [Fact]
    public void GlobalFromACall_FunctionDeclaredAboveReturnsItAsTheSameMap_IsAccepted() =>
        AssertNoErrors("""
            fn strings(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            fn same(): map<string, string> {
                return g
            }
            g := strings()
            """);

    // -----------------------------------------------------------------------
    // A function declared above an annotated global collection reads its element type
    // -----------------------------------------------------------------------

    // Phase 1.5 gives an annotated global array the annotation's element type, so a function
    // declared above it reads `xs[0]` as a `string`, as it does when `xs` comes first
    // (#281 review, finding 11; D-464).
    [Fact]
    public void GlobalAnnotatedArray_FunctionDeclaredAboveReadsAnElement_IsTypedByTheAnnotation() =>
        AssertSingleError("""
            fn early(): int {
                return xs[0] + 1
            }
            xs: string[] := ["a"]
            """, "E0002", 2, 12);

    [Fact]
    public void GlobalAnnotatedArray_FunctionDeclaredAboveReadsAnElementAsItsType_IsAccepted() =>
        AssertNoErrors("""
            fn early(): string {
                return xs[0] + "b"
            }
            xs: string[] := ["a"]
            """);

    [Fact]
    public void GlobalReadonlyAnnotatedArray_FunctionDeclaredAboveReadsAnElement_IsTypedByTheAnnotation() =>
        AssertSingleError("""
            fn early(): int {
                return xs[0] + 1
            }
            readonly xs: string[] := ["a"]
            """, "E0002", 2, 12);

    [Fact]
    public void GlobalNullableAnnotatedArray_FunctionDeclaredAboveReadsAnElement_IsTypedByTheAnnotation() =>
        AssertSingleError("""
            fn early(): int {
                return (xs ?? [])[0] + 1
            }
            xs: string[]? := ["a"]
            """, "E0002", 2, 12);

    // An element of an array of functions carries the annotation's shape: a call through it
    // with a `string` is E0004 at the argument, and with an `int` it is an `int`.
    [Fact]
    public void GlobalAnnotatedArrayOfFunctions_FunctionDeclaredAboveCallsAnElementWithAString_IsE0004() =>
        AssertSingleError("""
            fn early(): int {
                return fs[0]("bad")
            }
            inc: fn(int): int := (n) => n + 1
            fs: (fn(int): int)[] := [inc]
            """, "E0004", 2, 18);

    [Fact]
    public void GlobalAnnotatedArrayOfFunctions_FunctionDeclaredAboveCallsAnElementWithAnInt_IsAccepted() =>
        AssertNoErrors("""
            fn early(): int {
                return fs[0](2)
            }
            inc: fn(int): int := (n) => n + 1
            fs: (fn(int): int)[] := [inc]
            """);

    // A nested array carries its inner element type to every depth.
    [Fact]
    public void GlobalAnnotatedNestedArray_FunctionDeclaredAboveReadsAnInnerElement_IsTypedByTheAnnotation() =>
        AssertSingleError("""
            fn early(): int {
                return xss[0][0] + 1
            }
            xss: string[][] := [["a"]]
            """, "E0002", 2, 12);

    [Fact]
    public void GlobalAnnotatedNestedArray_FunctionDeclaredAboveReturnsAnInnerElement_IsAccepted() =>
        AssertNoErrors("""
            fn early(): int {
                return xss[0][0]
            }
            xss: int[][] := [[1]]
            """);

    // A struct element carries its type's name, so its fields are known.
    [Fact]
    public void GlobalAnnotatedStructArray_FunctionDeclaredAboveReadsAMissingField_IsE1002() =>
        AssertSingleError("""
            type P { x: int }
            fn early(): int {
                return ps[0].y
            }
            ps: P[] := [P { x: 1 }]
            """, "E1002", 3, 12);

    [Fact]
    public void GlobalAnnotatedStructArray_FunctionDeclaredAboveReadsAField_IsAccepted() =>
        AssertNoErrors("""
            type P { x: int }
            fn early(): int {
                return ps[0].x
            }
            ps: P[] := [P { x: 1 }]
            """);

    // The map's route already carried the value type, an array value's element type
    // included; pinned beside the array's.
    [Fact]
    public void GlobalAnnotatedMapOfArrays_FunctionDeclaredAboveReadsAnInnerElement_IsTypedByTheAnnotation() =>
        AssertSingleError("""
            fn early(): string {
                return (m["k"] ?? [])[0]
            }
            m: map<string, int[]> := map<string, int[]>{ "k": [1] }
            """, "E0005", 2, 12);

    [Fact]
    public void GlobalAnnotatedMapOfArrays_FunctionDeclaredAboveReadsAnInnerElementAsItsType_IsAccepted() =>
        AssertNoErrors("""
            fn early(): int {
                return (m["k"] ?? [])[0] + 1
            }
            m: map<string, int[]> := map<string, int[]>{ "k": [1] }
            """);

    // -----------------------------------------------------------------------
    // What still passes
    // -----------------------------------------------------------------------

    [Fact]
    public void SameTypedAssignments_AreAccepted() =>
        AssertNoErrors(Structs + """
            xs: int[] := [1]
            xs = [2, 3]
            ys: A[] := [A { x: 1 }]
            ys = [A { x: 2 }]
            zs: int[][] := [[1]]
            zs = [[2], [3]]
            m: map<string, int> := map<string, int>{ "k": 1 }
            m = map<string, int>{ "j": 2 }
            n: map<string, A> := map<string, A>{}
            n = map<string, A>{}
            ns: int[]? := [1]
            ns = [2]
            ns = nil
            """);

    [Theory]
    [InlineData("v: string := \"a\"", "[v]", "[\"k\"]")]
    [InlineData("v: int := 1", "[v]", "[2]")]
    [InlineData("v: float := 1.5", "[v, 2.5]", "[3.5]")]
    [InlineData("v: bool := true", "[v]", "[false]")]
    public void ArrayInferredFromAnAnnotatedScalar_ReassignedALiteral_IsAccepted(string declaration, string initial, string next) =>
        // An annotated scalar binding names its annotation ('string', 'int') where a struct
        // names its type, and the array literal read that name as an element identity, which a
        // literal of the same element type does not carry (D-464).
        AssertNoErrors($"{declaration}\nxs := {initial}\nxs = {next}\n");

    [Fact]
    public void TernaryOfArraysOfAnnotatedAndInferredInt_IsAccepted() =>
        // R-86: `[a]` with `a: int` carried the element identity 'int' and `[b]` with `b := 0`
        // none, so the arms' element types did not match.
        AssertNoErrors("""
            a: int := 5
            b := 0
            n := 1
            xs := n > 0 ? [b] : [a]
            """);

    [Fact]
    public void SwitchOfArraysOfAnnotatedAndInferredInt_IsAccepted() =>
        AssertNoErrors("""
            a: int := 5
            b := 0
            n := 1
            xs := (n switch { 0 => [b], _ => [a] })
            """);

    [Fact]
    public void NestedArraysOfAnnotatedAndInferredInt_AreAccepted() =>
        AssertNoErrors("""
            v25 := 2
            v26: int := v25
            m := [[v26, 2], [2, v25]]
            """);

    [Fact]
    public void ArrayInferredFromAnAnnotatedStruct_ReassignedALiteral_IsAccepted() =>
        AssertNoErrors(Structs + """
            a: A := A { x: 1 }
            xs := [a]
            xs = [A { x: 2 }]
            """);

    [Fact]
    public void ArrayInferredFromAnAnnotatedStruct_ReassignedAnotherStruct_IsE0001() =>
        AssertSingleError(Structs + """
            a: A := A { x: 1 }
            xs := [a]
            xs = [B { y: 2 }]
            """, "E0001", 5, 6);

    [Fact]
    public void FloatArray_ReassignedWideningLiteral_IsAccepted() =>
        AssertNoErrors("""
            xs: float[] := [1.5]
            xs = [1, 2.5]
            xs = [2.5, 3.5]
            """);

    [Fact]
    public void FunctionArray_ReassignedSameShape_IsAccepted() =>
        AssertNoErrors("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            hs: (fn(float): float)[] := [(n) => n + 1.0]
            fs = hs
            fs = [(n) => n - 1.0]
            """);

    [Fact]
    public void Fields_SameTypedAssignmentsDefaultsAndConstruction_AreAccepted() =>
        AssertNoErrors("""
            type T {
                xs: int[] = [1]
                m: map<string, int> = map<string, int>{ "k": 1 }
            }
            t := T {}
            t.xs = [2]
            t.m = map<string, int>{ "j": 2 }
            u := T { xs: [3], m: map<string, int>{} }
            """);

    [Fact]
    public void MapArgumentsAndResults_SameValueType_AreAccepted() =>
        AssertNoErrors("""
            fn make(): map<string, int> {
                return map<string, int>{ "k": 7 }
            }
            fn use(m: map<string, int> = map<string, int>{}): int {
                return m["k"] ?? 0
            }
            use2: fn(map<string, int>): int := (m) => 1
            make2: fn(): map<string, int> := () => map<string, int>{ "k": 7 }
            a := use(make())
            b := use2(make2())
            c := use2(make())
            m: map<string, int> := make()
            m = make2()
            """);

    [Fact]
    public void EmptyArrayLiteral_AssignedToTypedArray_IsAccepted() =>
        AssertNoErrors("""
            xs: int[] := [1]
            xs = []
            """);

    [Fact]
    public void ArrayWithNoElementDescriptor_AssignedToTypedArray_StaysPermissive() =>
        // A struct field's array carries no element descriptor when read (R-89), so it is
        // not compared, as it is not for a binding's ':='.
        AssertNoErrors("""
            xs: int[] := [1]
            xs = #{ v: ["a"] }.v
            """);

    [Fact]
    public void AnonymousStructField_AssignedAnotherElementType_StaysPermissive() =>
        // An anonymous struct's fields are known from the first literal of their shape, and
        // a later literal of the same shape and another element type shares them, so a field
        // assignment compares only a declared type's fields. R-89 records the gap.
        AssertNoErrors("""
            a := #{ v: [1] }
            b := #{ v: ["x"] }
            b.v = ["y"]
            a.v = ["z"]
            """);

    [Fact]
    public void ArrayAssignedWithUnknownElement_StaysPermissive() =>
        AssertNoErrors("""
            xs: int[] := [1]
            ys := [1].filter(n => n > 0)
            xs = ys
            """);

    [Fact]
    public void CompoundAssignment_ArrayOperand_IsStillE0002() =>
        AssertSingleError("""
            xs: int[] := [1]
            xs += ["a"]
            """, "E0002", 2, 1);

    [Fact]
    public void IndexAssignment_NestedArrayOfOtherElement_IsStillE0001() =>
        AssertSingleError("""
            xs: int[][] := [[1]]
            xs[0] = ["a"]
            """, "E0001", 2, 9);

    [Fact]
    public void IndexAssignment_MapValueOfOtherArrayElement_IsStillE0001() =>
        AssertSingleError("""
            m: map<string, int[]> := map<string, int[]>{}
            m["k"] = ["a"]
            """, "E0001", 2, 10);
}
