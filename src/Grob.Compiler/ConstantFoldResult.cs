using Grob.Compiler.Ast;
using Grob.Core;

namespace Grob.Compiler;

/// <summary>
/// The outcome of folding a compile-time constant expression (D-473): a value, a fault at a
/// sub-expression, or neither, when the expression is not one the folder can evaluate.
/// </summary>
/// <param name="Value">The folded value; <see langword="null"/> on a fault or when unresolved.</param>
/// <param name="Fault">The fault, or <see cref="ConstantFoldFault.None"/>.</param>
/// <param name="FaultSite">The sub-expression whose operation faulted; set only with a fault.</param>
internal readonly record struct ConstantFoldResult(GrobValue? Value, ConstantFoldFault Fault, Expression? FaultSite) {
    /// <summary>An expression the folder cannot evaluate: not a constant form, or one that reads an unresolved constant.</summary>
    public static ConstantFoldResult Unresolved { get; } = new(null, ConstantFoldFault.None, null);

    /// <summary>A folded value.</summary>
    public static ConstantFoldResult Of(GrobValue value) => new(value, ConstantFoldFault.None, null);

    /// <summary>A fault raised by the operation at <paramref name="site"/>.</summary>
    public static ConstantFoldResult Faulted(ConstantFoldFault fault, Expression site) => new(null, fault, site);
}
