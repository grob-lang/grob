using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>
/// The checker's rules for an index, <c>receiver[index]</c>, in every form: a read, an
/// assignment, a compound assignment and an increment (D-473). Only an array and a map can
/// be indexed at run time; before D-473 every other receiver, and an array index of a type
/// other than <c>int</c>, type-checked and then stopped the VM with an internal error.
/// <list type="bullet">
/// <item>A receiver whose type is known and has no index is E0018 (R-75).</item>
/// <item>A receiver of nullable array or map type is E0101 unless narrowed.</item>
/// <item>An array index must be an <c>int</c> and a map key a <c>string</c>: another kind is
/// E0001 and a nullable one E0104 (R-93).</item>
/// <item>A receiver or an index of unknown type is not checked.</item>
/// </list>
/// </summary>
public sealed class TypeCheckerIndexTests {
    private static DiagnosticBag TypeCheckSource(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source, bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        TypeChecker checker = new(bag, SharedCatalogue.Stdlib);
        checker.Check(unit);
        return bag;
    }

    private static Diagnostic AssertSingle(DiagnosticBag bag, string code, int line, int column) {
        Diagnostic d = Assert.Single(bag.Errors);
        Assert.Equal(code, d.Code);
        Assert.Equal(line, d.Range.Start.Line);
        Assert.Equal(column, d.Range.Start.Column);
        return d;
    }

    private static void AssertNoErrors(DiagnosticBag bag) =>
        Assert.False(bag.HasErrors, FormatDiagnostics(bag));

    // -----------------------------------------------------------------------
    // E0018 — a receiver of a type with no index (R-75)
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("one := 1\nprint(one[0])\n", "'one' has type 'int'")]
    [InlineData("b := true\nprint(b[0])\n", "'b' has type 'bool'")]
    [InlineData("f := 1.5\nprint(f[0])\n", "'f' has type 'float'")]
    [InlineData("s := \"abc\"\nprint(s[0])\n", "'s' has type 'string'")]
    [InlineData("g := guid.newV4()\nprint(g[0])\n", "'g' has type 'guid'")]
    [InlineData("d := date.now()\nprint(d[0])\n", "'d' has type 'date'")]
    [InlineData("r := /a/\nprint(r[0])\n", "'r' has type 'Regex'")]
    [InlineData("p := #{ x: 1 }\nprint(p[0])\n", "'p' has type 'struct'")]
    [InlineData("f := () => 1\nprint(f[0])\n", "'f' has type 'fn'")]
    [InlineData("n: int? := 1\nprint(n[0])\n", "'n' has type 'int?'")]
    [InlineData("g: guid? := guid.newV4()\nprint(g[0])\n", "'g' has type 'guid?'")]
    public void Read_ReceiverWithNoIndex_IsE0018(string source, string subject) {
        Diagnostic d = AssertSingle(TypeCheckSource(source), "E0018", line: 2, column: 7);
        Assert.Contains(subject, d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_StringLiteralReceiver_IsE0018() {
        Diagnostic d = AssertSingle(TypeCheckSource("print(\"abc\"[0])\n"), "E0018", line: 1, column: 7);
        Assert.Contains("The indexed value has type 'string'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_UserStructReceiver_IsE0018() {
        Diagnostic d = AssertSingle(TypeCheckSource("""
            type Point {
                x: int
            }
            p := Point { x: 1 }
            print(p[0])
            """), "E0018", line: 5, column: 7);
        Assert.Contains("'p' has type 'Point'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Read_CallResultReceiver_IsE0018() =>
        AssertSingle(TypeCheckSource("""
            fn count(): int {
                return 1
            }
            print(count()[0])
            """), "E0018", line: 4, column: 7);

    [Theory]
    [InlineData("one := 1\none[0] = 2\n")]
    [InlineData("one := 1\none[0] += one\n")]
    [InlineData("one := 1\none[0]++\n")]
    [InlineData("s := \"abc\"\ns[0] = \"x\"\n")]
    public void Write_ReceiverWithNoIndex_IsE0018(string source) =>
        AssertSingle(TypeCheckSource(source), "E0018", line: 2, column: 1);

    // The inner index is the root cause: the outer one, and the `&&` above it, report nothing more.
    [Fact]
    public void Read_IndexOfARefusedIndex_IsOneDiagnostic() =>
        AssertSingle(TypeCheckSource("print((1[0])[0] && true)\n"), "E0018", line: 1, column: 8);

    [Fact]
    public void Read_IndexIntoAnIntElement_IsE0018() =>
        AssertSingle(TypeCheckSource("xs := [1, 2]\nprint(xs[0][1])\n"), "E0018", line: 2, column: 7);

    [Theory]
    [InlineData("f := (n) => n[0]\n")]
    [InlineData("f := (n) => n[0] + 1\n")]
    public void UnknownReceiver_IsNotChecked(string source) => AssertNoErrors(TypeCheckSource(source));

    [Theory]
    [InlineData("xs := [1, 2]\nprint(xs[1])\n")]
    [InlineData("xs := [[1], [2]]\nprint(xs[0][0])\n")]
    [InlineData("xs := [1, 2]\nxs[0] = 3\nxs[1] += 1\nxs[0]++\n")]
    [InlineData("m := map<string, int>{ \"a\": 1 }\nprint(m[\"a\"])\nm[\"b\"] = 2\n")]
    public void IndexableReceiver_HasNoError(string source) => AssertNoErrors(TypeCheckSource(source));

    // -----------------------------------------------------------------------
    // E0101 — a receiver of nullable array or map type
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("a: int[]? := nil\nprint(a[0])\n", 7)]
    [InlineData("a: int[]? := nil\na[0] = 1\n", 1)]
    [InlineData("a: int[]? := nil\na[0] += 1\n", 1)]
    [InlineData("a: int[]? := nil\na[0]++\n", 1)]
    [InlineData("m: map<string, int>? := nil\nprint(m[\"k\"])\n", 7)]
    [InlineData("xs := nil\nprint(xs[0])\n", 7)]
    public void NullableReceiver_IsE0101(string source, int column) {
        Diagnostic d = AssertSingle(TypeCheckSource(source), "E0101", line: 2, column: column);
        Assert.Contains("may be nil", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NullableReceiver_MapValueOfArrayType_IsE0101() =>
        AssertSingle(TypeCheckSource("m := map<string, int[]>{ \"k\": [1] }\nprint(m[\"k\"][0])\n"),
            "E0101", line: 2, column: 7);

    [Fact]
    public void NullableReceiver_Narrowed_HasNoError() => AssertNoErrors(TypeCheckSource("""
        a: int[]? := [1]
        if (a != nil) {
            print(a[0])
            a[0] = 2
        }
        """));

    [Fact]
    public void NullableReceiver_Unwrapped_HasNoError() =>
        AssertNoErrors(TypeCheckSource("a: int[]? := nil\nprint((a ?? [1])[0])\n"));

    // -----------------------------------------------------------------------
    // E0001 / E0104 — an array index that is not an int, a map key that is not
    // a string (R-93)
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData("names[names]", "'array'")]
    [InlineData("names[\"x\"]", "'string'")]
    [InlineData("names[1.5]", "'float'")]
    [InlineData("names[true]", "'bool'")]
    [InlineData("names[nil]", "'nil'")]
    public void ArrayIndex_NotAnInt_IsE0001AtTheIndex(string read, string kind) {
        Diagnostic d = AssertSingle(TypeCheckSource($"names := [\"a\", \"b\"]\nprint({read})\n"),
            "E0001", line: 2, column: 13);
        Assert.Contains("An array index must be an 'int'", d.Message, StringComparison.Ordinal);
        Assert.Contains(kind, d.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("names[\"x\"] = \"c\"\n")]
    [InlineData("names[1.5] += \"c\"\n")]
    public void ArrayIndexWrite_NotAnInt_IsE0001AtTheIndex(string write) =>
        AssertSingle(TypeCheckSource($"names := [\"a\", \"b\"]\n{write}"), "E0001", line: 2, column: 7);

    [Fact]
    public void ArrayIndexIncrement_NotAnInt_IsE0001AtTheIndex() =>
        AssertSingle(TypeCheckSource("xs := [1, 2]\nxs[\"a\"]++\n"), "E0001", line: 2, column: 4);

    [Fact]
    public void ArrayIndex_NullableInt_IsE0104() {
        Diagnostic d = AssertSingle(TypeCheckSource("names := [\"a\", \"b\"]\ni: int? := 0\nprint(names[i])\n"),
            "E0104", line: 3, column: 13);
        Assert.Contains("'int?'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ArrayIndex_NullableIntNarrowed_HasNoError() => AssertNoErrors(TypeCheckSource("""
        names := ["a", "b"]
        i: int? := 0
        if (i != nil) {
            print(names[i])
        }
        """));

    [Fact]
    public void MapKey_NotAString_IsE0001AtTheKey() {
        Diagnostic d = AssertSingle(TypeCheckSource("m := map<string, int>{ \"a\": 1 }\nprint(m[1])\n"),
            "E0001", line: 2, column: 9);
        Assert.Contains("A map key must be a 'string'", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MapKeyWrite_NotAString_IsE0001AtTheKey() =>
        AssertSingle(TypeCheckSource("m := map<string, int>{ \"a\": 1 }\nm[2] = 3\n"), "E0001", line: 2, column: 3);

    [Fact]
    public void MapKey_NullableString_IsE0104() =>
        AssertSingle(TypeCheckSource("m := map<string, int>{ \"a\": 1 }\nk: string? := \"a\"\nprint(m[k])\n"),
            "E0104", line: 3, column: 9);

    [Theory]
    [InlineData("names := [\"a\", \"b\"]\ni := 1\nprint(names[i])\nprint(names[i + 1 - 1])\n")]
    [InlineData("names := [\"a\", \"b\"]\nf := (i) => names[i]\n")]
    [InlineData("m := map<string, int>{ \"a\": 1 }\nk := \"a\"\nprint(m[k])\n")]
    public void IndexOfTheRightKind_OrUnknown_HasNoError(string source) => AssertNoErrors(TypeCheckSource(source));

    [Fact]
    public void ThreeIndexErrors_AreThreeDiagnostics() {
        DiagnosticBag bag = TypeCheckSource("""
            one := 1
            names := ["a"]
            print(one[0])
            print(names["x"])
            i: int? := 0
            print(names[i])
            """);
        Assert.Equal(["E0018", "E0001", "E0104"], bag.Errors.Select(d => d.Code));
        Assert.Equal([(3, 7), (4, 13), (6, 13)], bag.Errors.Select(d => (d.Range.Start.Line, d.Range.Start.Column)));
    }
}
