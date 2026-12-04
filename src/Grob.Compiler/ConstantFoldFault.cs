namespace Grob.Compiler;

/// <summary>
/// Why folding a compile-time constant expression failed (D-473). Each fault is one the same
/// operation raises at run time: <see cref="IntegerOverflow"/> as E5001, the integer zero
/// divisors as E5002 and E5003 and the float zero divisors as E5004 and E5005 (D-273). The
/// checker reports any of them as E0207.
/// </summary>
internal enum ConstantFoldFault {
    /// <summary>The expression folded to a value, or could not be folded at all.</summary>
    None,

    /// <summary>An <c>int</c> result outside the 64-bit range.</summary>
    IntegerOverflow,

    /// <summary>An <c>int</c> <c>/</c> by zero.</summary>
    IntegerDivisionByZero,

    /// <summary>An <c>int</c> <c>%</c> by zero.</summary>
    IntegerModuloByZero,

    /// <summary>A <c>float</c> <c>/</c> by <c>0.0</c> or <c>-0.0</c>.</summary>
    FloatDivisionByZero,

    /// <summary>A <c>float</c> <c>%</c> by <c>0.0</c> or <c>-0.0</c>.</summary>
    FloatModuloByZero,
}
