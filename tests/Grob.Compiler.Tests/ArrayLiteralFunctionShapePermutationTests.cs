using System.Text;

using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

using static Grob.Compiler.Tests.ParserTestHelpers;

namespace Grob.Compiler.Tests;

/// <summary>
/// The function shapes an array literal's elements carry combine whatever their order, at
/// every nesting level (D-463). Each row is a set of elements; every order of the set is
/// checked against one rule. An element gives a checking constraint (<c>g</c>, <c>g2</c> and
/// <c>h</c>, directly or inside inner arrays) or none (an element of unknown type, an untracked
/// function, an array of unknown contents and the empty literal <c>[]</c>). Two constraints that
/// conflict are one E0001, at the element that brings the second. Without a conflict, the
/// literal publishes a shape only when every element it holds was checked against it: an
/// untracked or unknown element leaves it unpublished, so a call through an element is
/// unchecked, and only the empty literal takes its siblings' shape.
/// </summary>
public sealed class ArrayLiteralFunctionShapePermutationTests {
    /// <summary>An element of the literal under test and what it contributes.</summary>
    /// <param name="Text">The element's source text.</param>
    /// <param name="IntShape">It brings <c>fn(int): int</c> as a constraint.</param>
    /// <param name="FloatShape">It brings <c>fn(float): float</c> as a constraint.</param>
    /// <param name="Unpublished">It leaves the literal publishing no shape.</param>
    public sealed record Item(string Text, bool IntShape, bool FloatShape, bool Unpublished);

    // u is the lambda's untyped parameter, so its type is unknown; box.op is an anonymous
    // struct's field, a function whose shape is not tracked; ee is a binding of [[]], whose
    // inner arrays are not known to stay empty once it is bound.
    private const string Prelude =
        "g: fn(int): int := (n) => n + 1\n" +
        "g2: fn(int): int := (n) => n * 2\n" +
        "h: fn(float): float := (n) => n * 2.0\n" +
        "box := #{ op: (s) => s + \"!\" }\n" +
        "ee := [[]]\n" +
        "mk := (u) => {\n";

    private const string LiteralIndent = "    fss := ";
    private const int LiteralLine = 7;
    private const int ProbeLine = 8;

    private static readonly IReadOnlyDictionary<string, Item> Depth1Items = new Dictionary<string, Item> {
        ["g"] = new("g", true, false, false),
        ["g2"] = new("g2", true, false, false),
        ["h"] = new("h", false, true, false),
        ["u"] = new("u", false, false, true),
        ["op"] = new("box.op", false, false, true),
    };

    private static readonly IReadOnlyDictionary<string, Item> Depth2Items = new Dictionary<string, Item> {
        ["empty"] = new("[]", false, false, false),
        ["g"] = new("[g]", true, false, false),
        ["g2"] = new("[g2]", true, false, false),
        ["h"] = new("[h]", false, true, false),
        ["u"] = new("[u]", false, false, true),
        ["op"] = new("[box.op]", false, false, true),
        ["filtered"] = new("[g].filter((f) => true)", false, false, true),
        ["uG"] = new("[u, g]", true, false, true),
        ["gOp"] = new("[g, box.op]", true, false, true),
    };

    private static readonly IReadOnlyDictionary<string, Item> Depth3Items = new Dictionary<string, Item> {
        ["empty"] = new("[]", false, false, false),
        ["emptyInner"] = new("[[]]", false, false, false),
        ["g"] = new("[[g]]", true, false, false),
        ["g2"] = new("[[g2]]", true, false, false),
        ["h"] = new("[[h]]", false, true, false),
        ["gOp"] = new("[[g], [box.op]]", true, false, true),
        ["hOpGrouped"] = new("([[h], [box.op]])", false, true, true),
        ["u"] = new("[[u]]", false, false, true),
        ["filtered"] = new("[[g].filter((f) => true)]", false, false, true),
        ["bound"] = new("ee", false, false, true),
    };

    private static IReadOnlyDictionary<string, Item> ItemsAt(int depth) => depth switch {
        1 => Depth1Items,
        2 => Depth2Items,
        _ => Depth3Items,
    };

    /// <summary>Every set of one, two or three distinct elements at each depth.</summary>
    public static TheoryData<int, string> Sets() {
        TheoryData<int, string> data = new();
        foreach (int depth in new[] { 1, 2, 3 }) {
            string[] keys = [.. ItemsAt(depth).Keys];
            for (int i = 0; i < keys.Length; i++) {
                data.Add(depth, keys[i]);
                for (int j = i + 1; j < keys.Length; j++) {
                    data.Add(depth, $"{keys[i]},{keys[j]}");
                    for (int k = j + 1; k < keys.Length; k++) {
                        data.Add(depth, $"{keys[i]},{keys[j]},{keys[k]}");
                    }
                }
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Sets))]
    public void ArrayLiteral_EveryOrderOfASet_FollowsTheSameRule(int depth, string set) {
        IReadOnlyDictionary<string, Item> items = ItemsAt(depth);
        List<string> failures = [];
        foreach (IReadOnlyList<Item> order in Permutations([.. set.Split(',').Select(key => items[key])])) {
            CheckOrder(depth, order, failures);
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static void CheckOrder(int depth, IReadOnlyList<Item> order, List<string> failures) {
        string literal = "[" + string.Join(", ", order.Select(item => item.Text)) + "]";
        int? conflictAt = ConflictIndex(order);
        if (conflictAt is int index) {
            Expect(failures, literal, probe: null, Check(literal, probe: null), ("E0001", LiteralLine, ElementColumn(order, index)));
            return;
        }
        bool published = order.Any(item => item.IntShape || item.FloatShape) && !order.Any(item => item.Unpublished);
        bool publishedInt = published && order.Any(item => item.IntShape);
        string access = "fss" + string.Concat(Enumerable.Repeat("[0]", depth));
        int argumentColumn = "    print(".Length + access.Length + 2;

        Expect(failures, literal, probe: null, Check(literal, probe: null), expected: null);
        string floatProbe = $"print({access}(2.5))";
        Expect(failures, literal, floatProbe, Check(literal, floatProbe),
            publishedInt ? ("E0004", ProbeLine, argumentColumn) : null);
        string stringProbe = $"print({access}(\"s\"))";
        Expect(failures, literal, stringProbe, Check(literal, stringProbe),
            published ? ("E0004", ProbeLine, argumentColumn) : null);
    }

    // The first element at which a constraint of each shape has been met.
    private static int? ConflictIndex(IReadOnlyList<Item> order) {
        bool intShape = false;
        bool floatShape = false;
        for (int i = 0; i < order.Count; i++) {
            intShape |= order[i].IntShape;
            floatShape |= order[i].FloatShape;
            if (intShape && floatShape) return i;
        }
        return null;
    }

    private static int ElementColumn(IReadOnlyList<Item> order, int index) =>
        LiteralIndent.Length + 2 + order.Take(index).Sum(item => item.Text.Length + 2);

    private static DiagnosticBag Check(string literal, string? probe) {
        StringBuilder source = new(Prelude);
        source.Append(LiteralIndent).Append(literal).Append('\n');
        if (probe is not null) source.Append("    ").Append(probe).Append('\n');
        source.Append("    return 1\n}\n");
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source.ToString(), bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        new TypeChecker(bag, SharedCatalogue.Stdlib).Check(unit);
        return bag;
    }

    private static void Expect(
            List<string> failures, string literal, string? probe, DiagnosticBag bag, (string Code, int Line, int Column)? expected) {
        string actual = string.Join("; ", bag.Errors.Select(d => $"{d.Code} {d.Range.Start.Line}:{d.Range.Start.Column}"));
        string wanted = expected is { } e ? $"{e.Code} {e.Line}:{e.Column}" : "";
        if (actual != wanted) {
            failures.Add($"{literal} {probe}: expected [{wanted}], got [{actual}] {FormatDiagnostics(bag)}");
        }
    }

    private static IEnumerable<IReadOnlyList<Item>> Permutations(IReadOnlyList<Item> items) {
        if (items.Count <= 1) {
            yield return items;
            yield break;
        }
        for (int i = 0; i < items.Count; i++) {
            List<Item> rest = [.. items];
            rest.RemoveAt(i);
            foreach (IReadOnlyList<Item> tail in Permutations(rest)) {
                yield return [items[i], .. tail];
            }
        }
    }
}
