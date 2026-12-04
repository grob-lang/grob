using Xunit;

using Grob.Core;
using Grob.Runtime;
using Grob.Torture.Fakes;

namespace Grob.Torture.Tests;

/// <summary>
/// An exception from any phase is a finding named by its phase, and a Grob runtime error or
/// <c>exit(n)</c> is not (prompt §1.1 and §4). The phase hook makes a phase throw on demand, so
/// these tests do not depend on an open defect; R-63 and R-60 are pinned from their own
/// reproducers as well, and R-96's reproducer, closed by D-465, runs with no finding.
/// </summary>
public sealed class OracleExceptionTests {
    private static readonly OracleBudget Budget = new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10));

    public static TheoryData<string> Phases => [.. Enum.GetNames<PipelinePhase>()];

    [Theory]
    [MemberData(nameof(Phases))]
    public void Run_InternalErrorInPhase_IsExceptionFindingForThatPhase(string phaseName) {
        PipelinePhase phase = Enum.Parse<PipelinePhase>(phaseName);
        var oracle = new Oracle(Budget, phaseHook: p => {
            if (p == phase) throw new GrobInternalException("slot 12 holds 'abc'");
        });

        OracleResult result = oracle.Run("print(1)\n");

        Assert.Equal(OutcomeKind.Finding, result.Outcome);
        Finding finding = Assert.Single(result.Findings);
        Assert.Equal(new Signature(phase, FindingClass.Exception, "GrobInternalException: slot # holds '…'"), finding.Signature);
        Assert.Equal("slot 12 holds 'abc'", finding.Message);
    }

    [Fact]
    public void Run_HostExceptionInCompilePhase_IsExceptionFinding() {
        var oracle = new Oracle(Budget, phaseHook: p => {
            if (p == PipelinePhase.Compile) throw new InvalidOperationException("no");
        });

        OracleResult result = oracle.Run("print(1)\n");

        Finding finding = Assert.Single(result.Findings);
        Assert.Equal(new Signature(PipelinePhase.Compile, FindingClass.Exception, "InvalidOperationException: no"), finding.Signature);
    }

    [Fact]
    public void Run_HostExceptionFromANative_IsRunPhaseFindingWithItsFrame() {
        var oracle = new Oracle(Budget, fakes: () => HostFakes.Create() with { Clock = new ThrowingClock() });

        OracleResult result = oracle.Run("print(date.now())\n");

        Finding finding = Assert.Single(result.Findings);
        // D-459: the VM reports a native's host exception as an internal error naming the native,
        // so it is still a Run-phase Exception finding, with the native's name in its signature.
        Assert.Equal(new Signature(PipelinePhase.Run, FindingClass.Exception,
                "GrobInternalException: native date.now threw InvalidOperationException, a host exception, " +
                "at line #. A native reports bad input from a script with NativeFaultException; " +
                "this is a defect in the native."),
            finding.Signature);
        Assert.Equal(OutcomeKind.Finding, result.Outcome);
        Assert.NotNull(finding.FirstFrame);
        Assert.StartsWith("Grob.Stdlib.", finding.FirstFrame, StringComparison.Ordinal);
    }

    [Fact]
    public void Run_RuntimeErrorWithRegisteredCode_IsRuntimeError() {
        var oracle = new Oracle(Budget, phaseHook: p => {
            if (p == PipelinePhase.Run) throw new GrobRuntimeException(ErrorCatalog.E5101.Code, 1, "out of range");
        });

        OracleResult result = oracle.Run("print(1)\n");

        Assert.Equal(OutcomeKind.RuntimeError, result.Outcome);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public void Run_RuntimeErrorWithUnregisteredCode_IsUnregisteredFinding() {
        var oracle = new Oracle(Budget, phaseHook: p => {
            if (p == PipelinePhase.Run) throw new GrobRuntimeException("X0001", 1, "made up");
        });

        OracleResult result = oracle.Run("print(1)\n");

        Finding finding = Assert.Single(result.Findings);
        Assert.Equal(new Signature(PipelinePhase.Run, FindingClass.Unregistered, "X0001"), finding.Signature);
    }

    [Fact]
    public void Run_R63LambdaOperandGivenInt_IsKindMismatchFinding() {
        // R-58 pinned this signature until D-460 closed it. R-63's lambda operand makes the same one.
        OracleResult result = new Oracle(Budget).Run("f := (n) => n + 2.5\nprint(f(1))\n");

        Finding finding = Assert.Single(result.Findings);
        Assert.Equal(KindMismatchSignature, finding.Signature);
    }

    [Fact]
    public void Run_R96LambdaReturnGivenIntForAFloatShape_IsNoFinding() {
        // R-96 pinned this signature until D-465 closed it: the lambda's int is widened.
        OracleResult result = new Oracle(Budget).Run("k: fn(): float := () => 1\nprint(k() / 2)\n");

        Assert.Equal(OutcomeKind.Clean, result.Outcome);
        Assert.Empty(result.Findings);
    }

    [Fact]
    public void Run_R60FilterGivenInt_IsNotCallableFinding() {
        OracleResult result = new Oracle(Budget).Run("xs := [1, 2]\nprint(xs.filter(5))\n");

        Finding finding = Assert.Single(result.Findings);
        Assert.Equal(new Signature(PipelinePhase.Run, FindingClass.Exception,
            "GrobInternalException: InvokeCallable: value of kind Int is not callable. The type checker should have rejected the call site."),
            finding.Signature);
    }

    private static Signature KindMismatchSignature { get; } = new(PipelinePhase.Run, FindingClass.Exception,
        "GrobInternalException: GrobValue kind mismatch: expected Float, actual Int.");

    private sealed class ThrowingClock : IClock {
        public DateTime UtcNow => throw new InvalidOperationException("clock unavailable");

        public TimeZoneInfo LocalZone => TimeZoneInfo.Utc;
    }
}
