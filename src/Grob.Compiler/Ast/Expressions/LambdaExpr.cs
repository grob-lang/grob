using Grob.Core;

namespace Grob.Compiler.Ast.Expressions;

/// <summary>
/// A lambda expression — <c>x =&gt; expr</c>, <c>x =&gt; { ... }</c>,
/// <c>(a, b) =&gt; expr</c>.
/// </summary>
/// <param name="Range">Source range covered by the whole lambda.</param>
/// <param name="Parameters">The lambda parameters.</param>
/// <param name="Body">The lambda body — expression or block.</param>
public sealed record LambdaExpr(
    SourceRange Range,
    IReadOnlyList<Parameter> Parameters,
    LambdaBody Body) : Expression(Range) {
    /// <summary>
    /// Set by the type checker (D-465) when the lambda is written where a function type
    /// returning <c>float</c> is expected, so the compiler widens an <c>int</c> result to
    /// <c>float</c> in the lambda's chunk, as it does a declared function's (D-460).
    /// <see langword="false"/> until type checking completes, and for a lambda with no
    /// such site.
    /// </summary>
    public bool WidensResultToFloat { get; set; }

    /// <inheritdoc/>
    public override T Accept<T>(AstVisitor<T> visitor) => visitor.VisitLambda(this);
}
