using System.Text;

using Grob.Cli;

using Xunit;

namespace Grob.Integration.Tests;

/// <summary>
/// An assignment to an array or map binding or field, a struct field's default and a map
/// argument are compared by the array's element type or the map's value type, as a binding's
/// <c>:=</c> is (R-101, D-464), where <c>xs = ["a"]</c> on an <c>int[]</c> once ran and
/// printed <c>a</c>, and a function declared to return <c>int</c> printed one from a map of
/// strings. A call's map result carries its value type. The same-typed forms still run.
/// </summary>
public sealed class CollectionAssignmentTests {
    private static (string Stdout, string Stderr, int ExitCode) RunSource(string source) {
        string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.grob");
        File.WriteAllText(path, source);
        try {
            var stdout = new StringWriter(new StringBuilder());
            var stderr = new StringWriter(new StringBuilder());
            int exitCode = new RunCommand(stdout, stderr, new StringReader(string.Empty), verbose: false).Run(path);
            return (stdout.ToString(), stderr.ToString(), exitCode);
        } finally {
            File.Delete(path);
        }
    }

    private static string FirstLine(string stderr) =>
        stderr.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n')[0];

    private static void AssertRefused(string source, string code, int line, int column) {
        (string stdout, string stderr, int exitCode) = RunSource(source);

        Assert.Equal(string.Empty, stdout);
        Assert.Equal(ExitCodes.CompileError, exitCode);
        Assert.StartsWith($"error[{code}]", FirstLine(stderr), StringComparison.Ordinal);
        // No digit may follow the column, so ':2:6' does not accept ':2:60'.
        Assert.Matches($":{line}:{column}(?!\\d)", stderr);
        Assert.DoesNotContain("E9001", stderr, StringComparison.Ordinal);
    }

    private static void AssertRuns(string source, string expected) {
        (string stdout, string stderr, int exitCode) = RunSource(source);

        Assert.Equal(string.Empty, stderr);
        Assert.Equal(0, exitCode);
        Assert.Equal(expected, stdout.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'));
    }

    // -----------------------------------------------------------------------
    // The row's reproducers, refused
    // -----------------------------------------------------------------------

    [Fact]
    public void Reproducer_StringArrayAssignedToIntArrayBinding_IsRefusedAtCompileTime() =>
        AssertRefused("""
            xs: int[] := [1]
            xs = ["a"]
            print(xs[0])
            """, "E0001", 2, 6);

    [Fact]
    public void Reproducer_StringArrayAssignedToIntArrayField_IsRefusedAtCompileTime() =>
        AssertRefused("""
            type T { xs: int[] }
            t := T { xs: [1] }
            t.xs = ["a"]
            print(t.xs[0])
            """, "E0001", 3, 8);

    [Fact]
    public void Reproducer_StringArrayAsIntArrayFieldDefault_IsRefusedAtCompileTime() =>
        AssertRefused("""
            type T { xs: int[] = ["a"] }
            t := T {}
            print(t.xs[0])
            """, "E0001", 1, 22);

    [Fact]
    public void Reproducer_StringMapAssignedToIntMapBinding_IsRefusedAtCompileTime() =>
        AssertRefused("""
            m: map<string, int> := map<string, int>{ "k": 1 }
            m = map<string, string>{ "k": "a" }
            print(m["k"])
            """, "E0001", 2, 5);

    [Fact]
    public void Reproducer_StringMapArgumentToIntMapParameter_IsRefusedAtCompileTime() =>
        AssertRefused("""
            fn f(m: map<string, int>): int {
                return m["k"] ?? 0
            }
            print(f(map<string, string>{ "k": "a" }))
            """, "E0004", 4, 9);

    [Fact]
    public void Reproducer_ArrayOfFunctionsOfAnotherShapeAssigned_IsRefusedAtCompileTime() =>
        AssertRefused("""
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            gs: (fn(int): int)[] := [(n) => n + 1]
            fs = gs
            print(fs[0](2.5))
            """, "E0001", 3, 6);

    [Fact]
    public void Reproducer_MapResultThroughFunctionValuesOfAnotherValueType_IsRefusedAtCompileTime() =>
        AssertRefused("""
            make: fn(): map<string, string> := () => map<string, string>{ "k": "a" }
            use: fn(map<string, int>): int := (m) => 1
            print(use(make()))
            """, "E0004", 3, 11);

    [Fact]
    public void MapResultOfADeclaredFunctionOfAnotherValueType_IsRefusedAtCompileTime() =>
        AssertRefused("""
            fn make(): map<string, string> {
                return map<string, string>{ "k": "a" }
            }
            fn use(m: map<string, int>): int {
                return m["k"] ?? 0
            }
            print(use(make()))
            """, "E0004", 7, 11);

    [Fact]
    public void MapFieldAssignedAnotherValueType_IsRefusedAtCompileTime() =>
        AssertRefused("""
            type T { m: map<string, int> }
            t := T { m: map<string, int>{ "k": 1 } }
            t.m = map<string, string>{ "k": "a" }
            print(1)
            """, "E0001", 3, 7);

    [Fact]
    public void MapFieldDefaultOfAnotherValueType_IsRefusedAtCompileTime() =>
        AssertRefused("""
            type T { m: map<string, int> = map<string, string>{ "k": "a" } }
            t := T {}
            print(1)
            """, "E0001", 1, 32);

    [Fact]
    public void ReturnedMapOfAnotherValueType_IsRefusedAtCompileTime() =>
        AssertRefused("""
            fn make(): map<string, int> {
                return map<string, string>{ "k": "a" }
            }
            print(1)
            """, "E0005", 2, 12);

    [Fact]
    public void IntLiteralAssignedToFloatArray_IsRefusedAsAnAnnotatedBindingIs() =>
        AssertRefused("""
            xs: float[] := [1.5]
            xs = [1, 2]
            print(xs[0])
            """, "E0001", 2, 6);

    // #281's review, finding 11: a function declared above an annotated global array read
    // no element type and stopped with `GrobValue kind mismatch: expected Int, actual
    // String` (D-464).
    [Fact]
    public void Finding11_FunctionDeclaredAboveAnnotatedGlobalArray_IsRefusedAtCompileTime() =>
        AssertRefused("""
            fn early(): int {
                return xs[0] + 1
            }
            xs: string[] := ["a"]
            print(early())
            """, "E0002", 2, 12);

    [Fact]
    public void Finding11_FunctionDeclaredAboveAnnotatedGlobalArrayOfFunctions_IsRefusedAtCompileTime() =>
        AssertRefused("""
            fn early(): int {
                return fs[0]("bad")
            }
            inc: fn(int): int := (n) => n + 1
            fs: (fn(int): int)[] := [inc]
            print(early())
            """, "E0004", 2, 18);

    // -----------------------------------------------------------------------
    // The same-typed forms run
    // -----------------------------------------------------------------------

    [Fact]
    public void Finding11_FunctionDeclaredAboveAnnotatedGlobalArrayReadAsItsType_Runs() =>
        AssertRuns("""
            fn early(): string {
                return xs[0] + "b"
            }
            xs: string[] := ["a"]
            print(early())
            """, "ab");

    // Refused before the fix for an `unknown` return, a well-typed program.
    [Fact]
    public void Finding11_FunctionDeclaredAboveAnnotatedGlobalArrayOfFunctionsCalledWithAnInt_Runs() =>
        AssertRuns("""
            fn early(): int {
                return fs[0](2)
            }
            inc: fn(int): int := (n) => n + 1
            fs: (fn(int): int)[] := [inc]
            print(early())
            """, "3");

    [Fact]
    public void SameTypedArrayMapAndFunctionArrayAssignments_Run() =>
        AssertRuns("""
            xs: int[] := [1]
            xs = [2, 3]
            m: map<string, int> := map<string, int>{ "k": 1 }
            m = map<string, int>{ "j": 2 }
            fs: (fn(float): float)[] := [(n) => n * 2.0]
            hs: (fn(float): float)[] := [(n) => n + 1.0]
            fs = hs
            print(xs[1])
            print(m["j"])
            print(fs[0](2.5))
            """, "3\n2\n3.5");

    [Fact]
    public void FloatArrayAssignedAWideningLiteral_Runs() =>
        AssertRuns("""
            xs: float[] := [1.5]
            xs = [1, 2.5]
            print(xs[0])
            """, "1.0");

    [Fact]
    public void SameTypedFieldAssignmentAndDefault_Run() =>
        AssertRuns("""
            type T {
                xs: int[] = [1]
                m: map<string, int> = map<string, int>{ "k": 1 }
            }
            t := T {}
            t.xs = [2]
            t.m = map<string, int>{ "j": 5 }
            print(t.xs[0])
            print(t.m["j"])
            """, "2\n5");

    [Fact]
    public void MapArgumentAndResultOfTheSameValueType_Run() =>
        AssertRuns("""
            fn make(): map<string, int> {
                return map<string, int>{ "k": 7 }
            }
            fn use(m: map<string, int>): int {
                return m["k"] ?? 0
            }
            make2: fn(): map<string, int> := () => map<string, int>{ "k": 8 }
            use2: fn(map<string, int>): int := (m) => m["k"] ?? 0
            print(use(make()))
            print(use2(make2()))
            print(use2(make()))
            """, "7\n8\n7");

    [Fact]
    public void ArraysOfAnnotatedAndInferredIntInATernaryAndNested_Run() =>
        AssertRuns("""
            a: int := 5
            b := 0
            n := 1
            xs := n > 0 ? [b] : [a]
            v25 := 2
            v26: int := v25
            m := [[v26, 2], [2, v25]]
            print(xs[0])
            print(m.length)
            """, "0\n2");

    [Fact]
    public void EmptyArrayAndNilAssignedToTypedArrays_Run() =>
        AssertRuns("""
            xs: int[] := [1]
            xs = []
            ys: int[]? := [1]
            ys = nil
            print(xs.length)
            print(ys == nil)
            """, "0\ntrue");
}
