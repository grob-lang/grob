using Grob.Compiler.Ast;
using Grob.Core;

using Xunit;

namespace Grob.Compiler.Tests;

/// <summary>
/// A property of a built-in type (<c>length</c> and <c>isEmpty</c> on an array and a string,
/// <c>length</c>, <c>isEmpty</c>, <c>keys</c> and <c>values</c> on a map) is read-only: the VM
/// computes it and its <c>SetProperty</c> has no field to write. Before D-469 an assignment such
/// as <c>xs.length = 2</c> passed the checker and stopped the VM with an internal error (R-104);
/// D-440 had refused only a named type's property. Each mutating target form (<c>=</c>,
/// compound assignment and <c>++</c>/<c>--</c>) is now E0204 at the checker.
/// </summary>
public sealed class TypeCheckerBuiltInPropertyAssignTests {
    private static DiagnosticBag Check(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source, bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        new TypeChecker(bag, SharedCatalogue.Stdlib).Check(unit);
        return bag;
    }

    private static string FormatErrors(DiagnosticBag bag) =>
        string.Join("; ", bag.Errors.Select(d => $"[{d.Code}] {d.Message}"));

    private static Diagnostic AssertSingleE0204(string source, int line, int column) {
        DiagnosticBag bag = Check(source);

        Diagnostic diag = Assert.Single(bag.Errors);
        Assert.Equal("E0204", diag.Code);
        Assert.Equal(line, diag.Range.Start.Line);
        Assert.Equal(column, diag.Range.Start.Column);
        return diag;
    }

    [Fact]
    public void ArrayLength_Assigned_ReportsE0204AtTheTarget() {
        Diagnostic diag = AssertSingleE0204("""
            xs: int[] := [1]
            xs.length = 2
            """, 2, 1);

        Assert.Contains("'length'", diag.Message);
        Assert.Contains("'T[]'", diag.Message);
    }

    [Fact]
    public void StringLength_Assigned_ReportsE0204AtTheTarget() {
        Diagnostic diag = AssertSingleE0204("""
            s := "abc"
            s.length = 2
            """, 2, 1);

        Assert.Contains("'length'", diag.Message);
        Assert.Contains("'string'", diag.Message);
    }

    [Fact]
    public void ArrayLength_CompoundAssigned_ReportsE0204AtTheStatement() =>
        AssertSingleE0204("""
            xs: int[] := [1]
            xs.length += 1
            """, 2, 1);

    [Fact]
    public void StringLength_Incremented_ReportsE0204AtTheStatement() =>
        AssertSingleE0204("""
            s := "abc"
            s.length++
            """, 2, 1);

    [Fact]
    public void MapLength_Assigned_ReportsE0204AtTheTarget() {
        Diagnostic diag = AssertSingleE0204("""
            m: map<string, int> := map<string, int>{ "a": 1 }
            m.length = 2
            """, 2, 1);

        Assert.Contains("'length'", diag.Message);
        Assert.Contains("'map<string, V>'", diag.Message);
    }

    [Fact]
    public void ArrayIsEmpty_Assigned_ReportsE0204AtTheTarget() =>
        AssertSingleE0204("""
            xs: int[] := [1]
            xs.isEmpty = true
            """, 2, 1);

    [Fact]
    public void StringIsEmpty_Assigned_ReportsE0204AtTheTarget() =>
        AssertSingleE0204("""
            s := "abc"
            s.isEmpty = true
            """, 2, 1);

    [Fact]
    public void MapKeys_Assigned_ReportsE0204AtTheTarget() =>
        AssertSingleE0204("""
            m: map<string, int> := map<string, int>{ "a": 1 }
            m.keys = ["b"]
            """, 2, 1);

    [Fact]
    public void MapValues_Assigned_ReportsE0204AtTheTarget() =>
        AssertSingleE0204("""
            m: map<string, int> := map<string, int>{ "a": 1 }
            m.values = [2]
            """, 2, 1);

    [Fact]
    public void ArrayElementLength_Assigned_ReportsE0204AtTheTarget() =>
        AssertSingleE0204("""
            xs: string[] := ["a"]
            xs[0].length = 1
            """, 2, 1);

    [Fact]
    public void ArrayLength_AssignedThroughReadonlyBinding_ReportsOneE0204WithTheReadonlyMessage() {
        Diagnostic diag = AssertSingleE0204("""
            readonly xs: int[] := [1]
            xs.length = 2
            """, 2, 1);

        Assert.Contains("`readonly`", diag.Message);
    }

    [Fact]
    public void ArrayUnknownMember_Assigned_ReportsOnlyE1002() {
        DiagnosticBag bag = Check("""
            xs: int[] := [1]
            xs.nope = 2
            """);

        Diagnostic diag = Assert.Single(bag.Errors);
        Assert.Equal("E1002", diag.Code);
        Assert.Equal(2, diag.Range.Start.Line);
        Assert.Equal(1, diag.Range.Start.Column);
    }

    [Fact]
    public void MapMethodName_Assigned_ReportsOnlyE1002() {
        DiagnosticBag bag = Check("""
            m: map<string, int> := map<string, int>{ "a": 1 }
            m.get = 2
            """);

        Diagnostic diag = Assert.Single(bag.Errors);
        Assert.Equal("E1002", diag.Code);
        Assert.Equal(2, diag.Range.Start.Line);
        Assert.Equal(1, diag.Range.Start.Column);
    }

    [Fact]
    public void BuiltInProperties_Read_StayValid() {
        DiagnosticBag bag = Check("""
            xs: int[] := [1]
            s := "abc"
            m: map<string, int> := map<string, int>{ "a": 1 }
            n := xs.length + s.length + m.length
            e := xs.isEmpty || s.isEmpty || m.isEmpty
            k := m.keys
            v := m.values
            xs[0] = 5
            """);

        Assert.False(bag.HasErrors, $"unexpected: {FormatErrors(bag)}");
    }
}
