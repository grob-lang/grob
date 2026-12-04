namespace Grob.Core;

/// <summary>
/// A stretch of a <see cref="TryRegion"/>'s guarded bytecode that an early exit has
/// already left (R-114, D-472). A <c>return</c>, <c>break</c> or <c>continue</c> runs a
/// compiled copy of each <c>finally</c> it crosses at the exit site (D-275), which sits
/// inside the offsets of every <c>try</c> the exit crosses. From the point where the exit
/// leaves a <c>try</c>, that <c>try</c> no longer guards the code: a throw there neither
/// matches its catch clauses nor runs its <c>finally</c> again, and moves on outward.
/// </summary>
/// <param name="Start">
/// Bytecode offset at which the exit leaves the region: the first instruction of the
/// region's own <c>finally</c> copy, or of the next copy outward for a region with no
/// <c>finally</c>.
/// </param>
/// <param name="End">
/// Bytecode offset just past the exit's last <c>finally</c> copy, where its transfer
/// instruction begins.
/// </param>
public readonly record struct TryExitRange(int Start, int End) {
    /// <summary>
    /// Returns <see langword="true"/> when an instruction ending at <paramref name="ip"/>,
    /// the VM's post-fetch position for a throw or a callee's return address, lies in this
    /// range: <c>Start &lt; ip &lt;= End</c>, the convention <see cref="TryRegion.EndOffset"/>
    /// uses.
    /// </summary>
    public bool Contains(int ip) => ip > Start && ip <= End;
}
