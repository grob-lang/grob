using Grob.Compiler.Ast;
using Grob.Core;
using Xunit;

using GrobCompiler = Grob.Compiler.Compiler;

namespace Grob.Compiler.Tests;

/// <summary>
/// Compiler / disassembler-shape tests for Sprint 7 Increment C — the
/// compiler-emitted <c>finally</c> copy at the try/catch normal-completion
/// convergence point (the existing <c>exitJumps</c> target in
/// <c>Compiler.VisitTry</c>, right before <see cref="OpCode.TryEnd"/>). Covers
/// normal completion of the try body and normal completion of every catch body
/// (§27's "when it runs", items 1 and 3) — a single compiled copy, since both
/// paths already converge there. The <c>return</c>/<c>break</c>/<c>continue</c>
/// emission chains and the VM's <c>finallyOffset</c> exceptional-path arm are
/// covered elsewhere (the emission-chain design is escalated to
/// <c>grob-unwind-specialist</c>). Decoded from the raw instruction stream —
/// <c>Grob.Compiler.Tests</c> does not reference <c>Grob.Vm</c>.
/// </summary>
public sealed class CompilerFinallyTests {
    private static Chunk CompileSource(string source) {
        DiagnosticBag bag = new();
        IReadOnlyList<Token> tokens = Lexer.Scan(source, bag);
        CompilationUnit unit = Parser.Parse(tokens, bag);
        new TypeChecker(bag, SharedCatalogue.Stdlib).Check(unit);
        Assert.False(bag.HasErrors,
            $"TypeChecker errors: {string.Join("; ", bag.Errors.Select(d => $"[{d.Code}] {d.Message}"))}");
        Chunk chunk = GrobCompiler.Compile(unit, bag);
        Assert.False(bag.HasErrors,
            $"Compiler errors: {string.Join("; ", bag.Errors.Select(d => $"[{d.Code}] {d.Message}"))}");
        return chunk;
    }

    private readonly record struct Instr(int Offset, OpCode Op, int Arg);

    private static List<Instr> Decode(Chunk chunk) {
        var result = new List<Instr>();
        int offset = 0;
        while (offset < chunk.Count) {
            int here = offset;
            var op = (OpCode)chunk.ReadByte(offset++);
            int arg = 0;
            switch (op) {
                case OpCode.ConstantLong:
                case OpCode.Jump:
                case OpCode.JumpIfFalse:
                case OpCode.JumpIfTrue:
                case OpCode.Loop:
                    arg = (chunk.ReadByte(offset) << 8) | chunk.ReadByte(offset + 1);
                    offset += 2;
                    break;
                case OpCode.Constant:
                case OpCode.DefineGlobal:
                case OpCode.GetGlobal:
                case OpCode.SetGlobal:
                case OpCode.GetLocal:
                case OpCode.SetLocal:
                case OpCode.Call:
                case OpCode.NewStruct:
                case OpCode.TryBegin:
                case OpCode.PopN:
                    arg = chunk.ReadByte(offset);
                    offset += 1;
                    break;
                default:
                    break;
            }
            result.Add(new Instr(here, op, arg));
        }
        return result;
    }

    /// <summary>Resolves a forward-<see cref="OpCode.Jump"/> instruction's target
    /// offset, mirroring <c>Compiler.PatchJump</c>'s offset arithmetic.</summary>
    private static int JumpTarget(Instr jump) => jump.Offset + 3 + jump.Arg;

    /// <summary>
    /// Locates every <see cref="OpCode.Constant"/>/<see cref="OpCode.ConstantLong"/>
    /// instruction pushing the int literal <paramref name="marker"/> — used as a
    /// distinctive, mechanism-agnostic marker for "this finally body ran here",
    /// since the emission-chain design (compiler-side enclosing-region stack,
    /// slot accounting) is not this test's concern, only the observable count and
    /// ordering of each finally's compiled copy.
    /// </summary>
    private static List<Instr> FindIntConstant(Chunk chunk, List<Instr> instrs, long marker) =>
        instrs.Where(i => (i.Op == OpCode.Constant || i.Op == OpCode.ConstantLong)
            && chunk.ReadConstant(i.Arg).IsInt && chunk.ReadConstant(i.Arg).AsInt() == marker).ToList();

    [Fact]
    public void Finally_NoFinally_RegionFinallyOffsetIsSentinel() {
        Chunk chunk = CompileSource("""
            try { x := 1 } catch (e: IoError) { y := 2 }
            """);

        List<Instr> instrs = Decode(chunk);
        TryRegion region = chunk.GetTryRegion(instrs.Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.Equal(-1, region.FinallyOffset);
    }

    [Fact]
    public void Finally_WithCatch_RegionFinallyOffsetIsSet() {
        Chunk chunk = CompileSource("""
            try { x := 1 } catch (e: IoError) { y := 2 } finally { z := 3 }
            """);

        List<Instr> instrs = Decode(chunk);
        TryRegion region = chunk.GetTryRegion(instrs.Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.True(region.FinallyOffset >= 0, "expected FinallyOffset to be set when a finally is present");
    }

    [Fact]
    public void Finally_EmittedAtConvergencePoint_BeforeTryEnd() {
        // The try body's own skip-catches Jump, and every non-last catch's own
        // exit Jump, converge on ONE point (the existing 'exitJumps' target).
        // The finally body is emitted once there, immediately before TryEnd —
        // covering both normal try completion and normal catch completion.
        Chunk chunk = CompileSource("""
            try { x := 1 } catch (e: IoError) { y := 2 } finally { z := 3 }
            """);

        List<Instr> instrs = Decode(chunk);
        Instr tryBeginInstr = instrs.Single(i => i.Op == OpCode.TryBegin);
        TryRegion region = chunk.GetTryRegion(tryBeginInstr.Arg);
        Instr tryEnd = instrs.Single(i => i.Op == OpCode.TryEnd);
        Instr skipCatchesJump = instrs.Single(i => i.Op == OpCode.Jump && i.Offset > tryBeginInstr.Offset
            && i.Offset < region.Handlers[0].HandlerOffset);

        Assert.Equal(region.FinallyOffset, JumpTarget(skipCatchesJump));
        Assert.True(region.FinallyOffset > region.Handlers[0].HandlerOffset,
            "the finally body must be emitted after the catch body, at the convergence point");
        Assert.True(region.FinallyOffset < tryEnd.Offset,
            "the finally body must be emitted before TryEnd");
    }

    [Fact]
    public void Finally_OnlyFinally_NoCatch_EmittedBeforeTryEnd() {
        // No catches means no skip-catches Jump at all (existing behaviour) — the
        // try body falls straight through into the finally body, then TryEnd.
        Chunk chunk = CompileSource("try { x := 1 } finally { y := 2 }\n");

        List<Instr> instrs = Decode(chunk);
        Instr tryBeginInstr = instrs.Single(i => i.Op == OpCode.TryBegin);
        TryRegion region = chunk.GetTryRegion(tryBeginInstr.Arg);
        Instr tryEnd = instrs.Single(i => i.Op == OpCode.TryEnd);

        Assert.Equal(region.EndOffset, region.FinallyOffset);
        Assert.True(region.FinallyOffset < tryEnd.Offset);
        Assert.DoesNotContain(instrs, i => i.Op == OpCode.Jump);
    }

    [Fact]
    public void Finally_MultipleCatches_AllConvergeOnSameFinallyOffset() {
        Chunk chunk = CompileSource("""
            try { x := 1 } catch (e: IoError) { y := 2 } catch f { z := 3 } finally { w := 4 }
            """);

        List<Instr> instrs = Decode(chunk);
        Instr tryBeginInstr = instrs.Single(i => i.Op == OpCode.TryBegin);
        TryRegion region = chunk.GetTryRegion(tryBeginInstr.Arg);

        // The try body's skip-catches Jump and the first (non-last) catch's own
        // exit Jump both land on the finally.
        List<Instr> jumps = instrs.Where(i => i.Op == OpCode.Jump).ToList();
        Assert.Equal(2, jumps.Count);
        Assert.All(jumps, j => Assert.Equal(region.FinallyOffset, JumpTarget(j)));
    }

    // -----------------------------------------------------------------------
    // TryRegion.BaseSlot (R-79, D-455): the slot count live when the try
    // begins, which the VM trims to before a finally runs on the throw path.
    // It is the slot a catch binding takes, so where a catch is present the
    // two must agree.
    // -----------------------------------------------------------------------

    [Fact]
    public void BaseSlot_TopLevelTryWithNoLocalsBelow_IsZero() {
        Chunk chunk = CompileSource("try { x := 1 } finally { y := 2 }\n");

        TryRegion region = chunk.GetTryRegion(Decode(chunk).Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.Equal(0, region.BaseSlot);
    }

    [Fact]
    public void BaseSlot_TryAfterTwoBlockLocals_IsTwoAndMatchesTheCatchBinding() {
        Chunk chunk = CompileSource("""
            {
                a := 1
                b := 2
                try { x := 1 } catch e { y := 2 } finally { z := 3 }
            }
            """);

        TryRegion region = chunk.GetTryRegion(Decode(chunk).Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.Equal(2, region.BaseSlot);
        Assert.Equal(region.Handlers[0].BindingSlot, region.BaseSlot);
    }

    [Fact]
    public void BaseSlot_TryInAFunctionAfterParametersAndALocal_CountsThemAll() {
        Chunk topLevel = CompileSource("""
            fn f(p: int, q: int): int {
                r := p + q
                try { s := r } catch e { t := 1 } finally { u := 2 }
                return r
            }
            """);
        Chunk fnChunk = NamedFunctionChunk(topLevel, Decode(topLevel), "f");

        TryRegion region = fnChunk.GetTryRegion(Decode(fnChunk).Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.Equal(3, region.BaseSlot);
        Assert.Equal(region.Handlers[0].BindingSlot, region.BaseSlot);
    }

    [Fact]
    public void BaseSlot_NestedTry_InnerBaseCountsTheOuterBodysLocals() {
        Chunk chunk = CompileSource("""
            try {
                x := 1
                y := 2
                try { z := 3 } finally { w := 4 }
            } finally { v := 5 }
            """);

        List<Instr> tryBegins = Decode(chunk).Where(i => i.Op == OpCode.TryBegin).ToList();
        TryRegion outer = chunk.GetTryRegion(tryBegins[0].Arg);
        TryRegion inner = chunk.GetTryRegion(tryBegins[1].Arg);

        Assert.Equal(0, outer.BaseSlot);
        Assert.Equal(2, inner.BaseSlot);
    }

    [Fact]
    public void BaseSlot_TryInsideForIn_CountsTheLoopsHiddenLocalsLikeTheCatchBinding() {
        Chunk chunk = CompileSource("""
            for i in 1..3 {
                try { x := i } catch e { y := 1 } finally { z := 2 }
            }
            """);

        TryRegion region = chunk.GetTryRegion(Decode(chunk).Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.Equal(2, region.BaseSlot); // the loop's counter and bound hold slots 0 and 1
        Assert.Equal(region.Handlers[0].BindingSlot, region.BaseSlot);
    }

    // -----------------------------------------------------------------------
    // TryRegion.TryEndOffset (R-80, D-457): the offset of the region's own
    // closing TryEnd, where the VM ends a finally that a throw runs.
    // -----------------------------------------------------------------------

    [Fact]
    public void TryEndOffset_TryWithCatchesAndNoFinally_IsItsTryEnd() {
        Chunk chunk = CompileSource("""
            try { x := 1 } catch (e: IoError) { y := 2 } catch f { z := 3 }
            """);

        List<Instr> instrs = Decode(chunk);
        TryRegion region = chunk.GetTryRegion(instrs.Single(i => i.Op == OpCode.TryBegin).Arg);

        Assert.Equal(instrs.Single(i => i.Op == OpCode.TryEnd).Offset, region.TryEndOffset);
    }

    [Fact]
    public void TryEndOffset_TriesNestedInAFinally_EachIsItsOwnTryEndAfterItsFinally() {
        Chunk chunk = CompileSource("""
            try {
                a := 1
            } finally {
                try {
                    try { b := 2 } catch (x: IoError) { c := 3 }
                } catch y { d := 4 } finally { e := 5 }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        List<Instr> tryBegins = instrs.Where(i => i.Op == OpCode.TryBegin).ToList();
        List<int> tryEnds = instrs.Where(i => i.Op == OpCode.TryEnd).Select(i => i.Offset).ToList();
        TryRegion outer = chunk.GetTryRegion(tryBegins[0].Arg);
        TryRegion middle = chunk.GetTryRegion(tryBegins[1].Arg);
        TryRegion inner = chunk.GetTryRegion(tryBegins[2].Arg);

        // The TryEnds are nested as the regions are: innermost first, the outer one last.
        Assert.Equal([inner.TryEndOffset, middle.TryEndOffset, outer.TryEndOffset], tryEnds);
        Assert.True(outer.FinallyOffset < middle.TryEndOffset,
            "a try nested in the finally ends inside it");
        Assert.True(middle.FinallyOffset < middle.TryEndOffset,
            "a region's TryEnd follows its own finally");
    }

    /// <summary>
    /// Locates a top-level named function's own compiled <see cref="Chunk"/> — the
    /// <see cref="OpCode.Constant"/>/<see cref="OpCode.ConstantLong"/> instruction
    /// immediately preceding the <see cref="OpCode.DefineGlobal"/> that binds
    /// <paramref name="name"/> holds the <c>BytecodeFunction</c> constant
    /// (<c>Compiler.VisitFnDecl</c>: <c>EmitConstant</c> then <c>DefineGlobal</c>).
    /// A named function compiles to its own <see cref="Chunk"/>, never inlined into
    /// the top-level chunk — a <c>return</c> inside it is invisible to a caller
    /// decoding the top-level chunk alone.
    /// </summary>
    private static Chunk NamedFunctionChunk(Chunk topLevel, List<Instr> topLevelInstrs, string name) {
        Instr defineGlobal = topLevelInstrs.Single(i =>
            i.Op == OpCode.DefineGlobal && topLevel.ReadConstant(i.Arg).AsString() == name);
        Instr fnConstant = topLevelInstrs.Last(i =>
            (i.Op == OpCode.Constant || i.Op == OpCode.ConstantLong) && i.Offset < defineGlobal.Offset);
        GrobFunction fn = topLevel.ReadConstant(fnConstant.Arg).AsFunction();
        Assert.IsType<BytecodeFunction>(fn);
        return ((BytecodeFunction)fn).Bytecode;
    }

    // -----------------------------------------------------------------------
    // Pending-finally-chain emission at return/break/continue (escalated to
    // grob-unwind-specialist — sub-problem 1). These assertions are
    // mechanism-agnostic: they check the observable ordering of each
    // finally's compiled copy via a distinctive int-literal marker, not any
    // particular slot-accounting implementation. Count assertions are framed
    // as "at least one copy exists at the crossing site" rather than an exact
    // total, since the pre-existing normal-completion convergence copy
    // (Increment C's already-built baseline) is emitted unconditionally
    // regardless of whether the try body's own bytecode can reach it — a try
    // body whose only statement is the early exit still gets that baseline
    // copy, so an exact count conflates it with the new crossing copy. The
    // "must NOT run" tests use an exact count instead, since any correctly
    // scoped implementation contributes only that same baseline, once.
    // -----------------------------------------------------------------------

    [Fact]
    public void Return_CrossingOneTryFinally_EmitsFinallyBodyBeforeReturn() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try { return 1 } finally { y := 777 }
                return 2
            }
            """);

        List<Instr> topLevelInstrs = Decode(chunk);
        Chunk fnChunk = NamedFunctionChunk(chunk, topLevelInstrs, "f");
        List<Instr> fnInstrs = Decode(fnChunk);
        List<Instr> marker = FindIntConstant(fnChunk, fnInstrs, 777);
        Instr firstReturn = fnInstrs.First(i => i.Op == OpCode.Return);

        Assert.Contains(marker, m => m.Offset < firstReturn.Offset);
    }

    [Fact]
    public void Break_DirectlyInsideTryFinally_EmitsFinallyBodyBeforeBreakJump() {
        Chunk chunk = CompileSource("""
            while (true) {
                try { break } finally { y := 777 }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        List<Instr> marker = FindIntConstant(chunk, instrs, 777);
        // No catches on this try (no exitJumps) and no other forward Jump in this
        // source — the only OpCode.Jump is the break's own.
        Instr breakJump = instrs.Single(i => i.Op == OpCode.Jump);

        Assert.Contains(marker, m => m.Offset < breakJump.Offset);
    }

    [Fact]
    public void Continue_DirectlyInsideTryFinally_EmitsFinallyBodyBeforeContinueLoop() {
        Chunk chunk = CompileSource("""
            while (true) {
                try { continue } finally { y := 777 }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        List<Instr> marker = FindIntConstant(chunk, instrs, 777);
        // 'continue' on a while (no forward-continue form) emits a backward
        // OpCode.Loop targeting the condition — it appears in the byte stream
        // before the loop's own end-of-body backward Loop (which follows the
        // rest of the — unreachable, since continue always transfers — body).
        Instr continueLoop = instrs.First(i => i.Op == OpCode.Loop);

        Assert.Contains(marker, m => m.Offset < continueLoop.Offset);
    }

    [Fact]
    public void Return_CrossingNestedTryFinally_EmitsBothBodiesInnerThenOuterBeforeReturn() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try {
                    try { return 1 } finally { y := 111 }
                } finally { z := 222 }
                return 2
            }
            """);

        List<Instr> topLevelInstrs = Decode(chunk);
        Chunk fnChunk = NamedFunctionChunk(chunk, topLevelInstrs, "f");
        List<Instr> fnInstrs = Decode(fnChunk);
        List<Instr> inner = FindIntConstant(fnChunk, fnInstrs, 111);
        List<Instr> outer = FindIntConstant(fnChunk, fnInstrs, 222);
        Instr firstReturn = fnInstrs.First(i => i.Op == OpCode.Return);

        // At least one copy of each, at the crossing site: the inner finally's
        // crossing copy strictly before the outer finally's crossing copy,
        // which is strictly before the Return it precedes.
        Assert.Contains(inner, m => m.Offset < firstReturn.Offset);
        Assert.Contains(outer, m => m.Offset < firstReturn.Offset);
        int innerCrossing = inner.Where(m => m.Offset < firstReturn.Offset).Min(m => m.Offset);
        int outerCrossing = outer.Where(m => m.Offset < firstReturn.Offset).Min(m => m.Offset);
        Assert.True(innerCrossing < outerCrossing, "inner finally must run before outer finally");
    }

    [Fact]
    public void Break_TargetingLoopOutsideOneInterveningTryFinally_RunsThatFinallyAtBreakSite() {
        // The (only) while loop is the break's target; the try wraps the break
        // directly, so breaking crosses — and must run — this try's finally.
        Chunk chunk = CompileSource("""
            while (true) {
                try { if (true) { break } } finally { y := 333 }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        List<Instr> marker = FindIntConstant(chunk, instrs, 333);
        // The bare 'if' with no else emits only JumpIfFalse (patched to fall
        // through); the break's own forward Jump is the only OpCode.Jump.
        Instr breakJump = instrs.Single(i => i.Op == OpCode.Jump);

        Assert.Contains(marker, m => m.Offset < breakJump.Offset);
    }

    [Fact]
    public void Break_TargetingLoopNestedInsideTryFinally_DoesNotAddAnExtraOuterFinallyCopy() {
        // The break targets the INNER while (nearest enclosing loop), which is
        // nested inside the try — the break never leaves the try/finally
        // construct, so no crossing copy is added. Only the pre-existing
        // normal-completion convergence copy (Increment C baseline) remains —
        // exactly once.
        Chunk chunk = CompileSource("""
            try {
                while (true) {
                    break
                }
            } finally { y := 444 }
            """);

        List<Instr> instrs = Decode(chunk);
        List<Instr> marker = FindIntConstant(chunk, instrs, 444);

        Assert.Single(marker);
    }

    [Fact]
    public void Break_TargetingOuterLoopThroughOneInterveningTryFinally_RunsOnlyThatOne() {
        // Two nested loops, each with its own try/finally. The break targets
        // the INNER loop, so the inner try's finally (f1) gets a crossing copy
        // at the break site (in addition to its own baseline convergence
        // copy) — but the outer try's finally (f2) is never crossed, so it
        // keeps only its single baseline convergence copy.
        Chunk chunk = CompileSource("""
            while (true) {
                try {
                    while (true) {
                        try { break } finally { f1 := 111 }
                    }
                } finally { f2 := 222 }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        List<Instr> f1 = FindIntConstant(chunk, instrs, 111);
        List<Instr> f2 = FindIntConstant(chunk, instrs, 222);
        Instr breakJump = instrs.Single(i => i.Op == OpCode.Jump);

        Assert.Contains(f1, m => m.Offset < breakJump.Offset);
        Assert.Single(f2);
    }

    // -----------------------------------------------------------------------
    // A crossed finally that holds a try/finally of its own (R-81). Compiling
    // the crossed copy pushes and pops the nested try's context while the
    // early exit walks the enclosing ones; the walk must not see the change.
    // Each crossed copy is a try of its own, with a region of its own.
    // -----------------------------------------------------------------------

    /// <summary>
    /// Asserts that the crossed copy of a finally holding <c>try { y := 111 } finally { z := 222 }</c>
    /// sits before <paramref name="exitOffset"/>: a <see cref="OpCode.TryBegin"/> of its own,
    /// whose region's finally holds the 222 marker, with the 111 marker in its body.
    /// </summary>
    private static void AssertNestedTryCopiedBefore(Chunk chunk, List<Instr> instrs, int exitOffset) {
        Instr copyBegin = instrs.Last(i => i.Op == OpCode.TryBegin && i.Offset < exitOffset);
        TryRegion copy = chunk.GetTryRegion(copyBegin.Arg);
        Instr body = FindIntConstant(chunk, instrs, 111).First(m => m.Offset > copyBegin.Offset);
        Instr fin = FindIntConstant(chunk, instrs, 222).First(m => m.Offset > copyBegin.Offset);

        Assert.True(body.Offset < copy.FinallyOffset, "the nested try's body is in its region");
        Assert.True(copy.FinallyOffset <= fin.Offset, "the nested finally follows its body");
        Assert.True(fin.Offset < copy.TryEndOffset, "the nested finally ends at its own TryEnd");
        Assert.True(copy.TryEndOffset < exitOffset, "the whole nested try runs before the exit");
    }

    [Fact]
    public void Return_CrossingFinallyHoldingTryFinally_CopiesTheNestedTryBeforeReturn() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try { return 1 } finally {
                    try { y := 111 } finally { z := 222 }
                }
            }
            """);

        List<Instr> topLevelInstrs = Decode(chunk);
        Chunk fnChunk = NamedFunctionChunk(chunk, topLevelInstrs, "f");
        List<Instr> fnInstrs = Decode(fnChunk);
        Instr firstReturn = fnInstrs.First(i => i.Op == OpCode.Return);

        AssertNestedTryCopiedBefore(fnChunk, fnInstrs, firstReturn.Offset);
    }

    [Fact]
    public void Return_CrossingFinallyHoldingTryFinally_EmitsPinnedBytecode() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try {
                    return 1
                } finally {
                    try {
                        y := 111
                    } finally {
                        z := 222
                    }
                }
            }
            """);

        Pinned pin = Pin(NamedFunctionChunk(chunk, Decode(chunk), "f"));

        // The return's copy of the finally (4..14) holds the nested try as region 1, whose
        // base slot sits above the parked return value (D-455); the convergence copy
        // (16..26) holds it again as region 2, at the try's own base.
        Assert.Equal([
            "0 TryBegin 0 @2",
            "2 Constant 0 @3",
            "4 TryBegin 1 @5",
            "6 Constant 1 @6",
            "8 PopN 1 @7",
            "10 Constant 2 @8",
            "12 PopN 1 @9",
            "14 TryEnd 0 @9",
            "15 Return 0 @3",
            "16 TryBegin 2 @5",
            "18 Constant 3 @6",
            "20 PopN 1 @7",
            "22 Constant 4 @8",
            "24 PopN 1 @9",
            "26 TryEnd 0 @9",
            "27 TryEnd 0 @10",
            "28 Nil 0 @11",
            "29 Return 0 @11",
        ], pin.Instructions);
        Assert.Equal(["0: int 1", "1: int 111", "2: int 222", "3: int 111", "4: int 222"], pin.Constants);
        Assert.Equal("2,2,3,3,5,5,6,6,7,7,8,8,9,9,9,3,5,5,6,6,7,7,8,8,9,9,9,10,11,11", pin.Lines);
        Assert.Equal([
            "2..16 finally 16 base 0 end 27 exits 4..15",
            "6..10 finally 10 base 1 end 14",
            "18..22 finally 22 base 0 end 26",
        ], pin.Regions);
    }

    [Fact]
    public void Break_CrossingFinallyHoldingTryFinally_EmitsPinnedBytecode() {
        Pinned pin = Pin(CompileSource("""
            while (true) {
                try {
                    break
                } finally {
                    try {
                        y := 111
                    } finally {
                        z := 222
                    }
                }
            }
            """));

        // The break's copy of the finally (6..16) holds the nested try as region 1, then
        // the break jumps past the loop's back-edge to 35, where the loop's exit lands too.
        Assert.Equal([
            "0 True 0 @1",
            "1 JumpIfFalse 31 ->35 @1",
            "4 TryBegin 0 @2",
            "6 TryBegin 1 @5",
            "8 Constant 0 @6",
            "10 PopN 1 @7",
            "12 Constant 1 @8",
            "14 PopN 1 @9",
            "16 TryEnd 0 @9",
            "17 Jump 15 ->35 @3",
            "20 TryBegin 2 @5",
            "22 Constant 2 @6",
            "24 PopN 1 @7",
            "26 Constant 3 @8",
            "28 PopN 1 @9",
            "30 TryEnd 0 @9",
            "31 TryEnd 0 @10",
            "32 Loop 35 ->0 @1",
            "35 Return 0 @11",
        ], pin.Instructions);
        Assert.Equal(["0: int 111", "1: int 222", "2: int 111", "3: int 222"], pin.Constants);
        Assert.Equal("1,1,1,1,2,2,5,5,6,6,7,7,8,8,9,9,9,3,3,3,5,5,6,6,7,7,8,8,9,9,9,10,1,1,1,11", pin.Lines);
        Assert.Equal([
            "6..20 finally 20 base 0 end 31 exits 6..17",
            "8..12 finally 12 base 0 end 16",
            "22..26 finally 26 base 0 end 30",
        ], pin.Regions);
    }

    [Fact]
    public void Continue_CrossingFinallyHoldingTryFinally_EmitsPinnedBytecode() {
        Pinned pin = Pin(CompileSource("""
            while (true) {
                try {
                    continue
                } finally {
                    try {
                        y := 111
                    } finally {
                        z := 222
                    }
                }
            }
            """));

        // The continue's copy of the finally (6..16) holds the nested try as region 1, then
        // the continue loops back to the condition at 0, as the loop's own back-edge does.
        Assert.Equal([
            "0 True 0 @1",
            "1 JumpIfFalse 31 ->35 @1",
            "4 TryBegin 0 @2",
            "6 TryBegin 1 @5",
            "8 Constant 0 @6",
            "10 PopN 1 @7",
            "12 Constant 1 @8",
            "14 PopN 1 @9",
            "16 TryEnd 0 @9",
            "17 Loop 20 ->0 @3",
            "20 TryBegin 2 @5",
            "22 Constant 2 @6",
            "24 PopN 1 @7",
            "26 Constant 3 @8",
            "28 PopN 1 @9",
            "30 TryEnd 0 @9",
            "31 TryEnd 0 @10",
            "32 Loop 35 ->0 @1",
            "35 Return 0 @11",
        ], pin.Instructions);
        Assert.Equal(["0: int 111", "1: int 222", "2: int 111", "3: int 222"], pin.Constants);
        Assert.Equal("1,1,1,1,2,2,5,5,6,6,7,7,8,8,9,9,9,3,3,3,5,5,6,6,7,7,8,8,9,9,9,10,1,1,1,11", pin.Lines);
        Assert.Equal([
            "6..20 finally 20 base 0 end 31 exits 6..17",
            "8..12 finally 12 base 0 end 16",
            "22..26 finally 26 base 0 end 30",
        ], pin.Regions);
    }

    /// <summary>
    /// A chunk's whole compiled contract, rendered for exact comparison: every instruction
    /// (offset, opcode, raw operand, a jump's resolved target and its line), the constant
    /// pool, the line of every byte and every try region.
    /// </summary>
    private sealed record Pinned(string[] Instructions, string[] Constants, string Lines, string[] Regions);

    // -----------------------------------------------------------------------
    // Exit ranges (R-114, D-472): an early exit leaves each try it crosses where
    // that try's finally copy begins (for a try with no finally, where the next
    // copy outward begins) and records the stretch up to its transfer, so a throw
    // there is not that try's to catch or to run its finally for.
    // -----------------------------------------------------------------------

    /// <summary>Offset of the first instruction pushing <paramref name="marker"/>.</summary>
    private static int FirstMarker(Chunk chunk, List<Instr> instrs, long marker) =>
        FindIntConstant(chunk, instrs, marker)[0].Offset;

    [Fact]
    public void ExitRanges_ReturnCrossingTwoTrys_EachLeavesWhereItsOwnCopyBegins() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try {
                    try { return 1 } finally { a := 111 }
                } finally { b := 222 }
            }
            """);

        Chunk fn = NamedFunctionChunk(chunk, Decode(chunk), "f");
        List<Instr> instrs = Decode(fn);
        int returnAt = instrs.First(i => i.Op == OpCode.Return).Offset;

        // Region 0 is the outer try, region 1 the inner: indices follow TryBegin order.
        Assert.Equal([new TryExitRange(FirstMarker(fn, instrs, 222), returnAt)], fn.GetTryRegion(0).ExitRanges);
        Assert.Equal([new TryExitRange(FirstMarker(fn, instrs, 111), returnAt)], fn.GetTryRegion(1).ExitRanges);
    }

    [Fact]
    public void ExitRanges_ReturnCrossingCatchOnlyTry_LeavesItWhereTheOuterCopyBegins() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try {
                    try { return 1 } catch e { c := 333 }
                } finally { b := 222 }
            }
            """);

        Chunk fn = NamedFunctionChunk(chunk, Decode(chunk), "f");
        List<Instr> instrs = Decode(fn);
        int returnAt = instrs.First(i => i.Op == OpCode.Return).Offset;
        var left = new TryExitRange(FirstMarker(fn, instrs, 222), returnAt);

        Assert.Equal([left], fn.GetTryRegion(0).ExitRanges);
        Assert.Equal([left], fn.GetTryRegion(1).ExitRanges);
    }

    [Fact]
    public void ExitRanges_ReturnFromCatchBody_CoversTheCatchBodysCopy() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try { throw RuntimeError { message: "x" } } catch e { return 2 } finally { b := 222 }
            }
            """);

        Chunk fn = NamedFunctionChunk(chunk, Decode(chunk), "f");
        List<Instr> instrs = Decode(fn);
        int returnAt = instrs.First(i => i.Op == OpCode.Return).Offset;

        Assert.Equal([new TryExitRange(FirstMarker(fn, instrs, 222), returnAt)], fn.GetTryRegion(0).ExitRanges);
    }

    [Fact]
    public void ExitRanges_BreakOfALoopInsideTheTry_RecordsNone() {
        Chunk chunk = CompileSource("""
            try {
                while (true) {
                    break
                }
            } finally { y := 444 }
            """);

        Assert.Empty(chunk.GetTryRegion(0).ExitRanges);
    }

    [Fact]
    public void ExitRanges_BreakCrossingCatchOnlyTryWithNoCopy_RecordsNone() {
        // Nothing runs between leaving the try and the break's Jump, so nothing to guard.
        Chunk chunk = CompileSource("""
            while (true) {
                try { break } catch e { y := 444 }
            }
            """);

        Assert.Empty(chunk.GetTryRegion(0).ExitRanges);
    }

    [Fact]
    public void ExitRanges_TwoReturnsCrossingOneTry_RecordsARangePerReturn() {
        Chunk chunk = CompileSource("""
            fn f(n: int): int {
                try {
                    if (n > 0) {
                        return 1
                    }
                    return 2
                } finally { b := 222 }
            }
            """);

        Chunk fn = NamedFunctionChunk(chunk, Decode(chunk), "f");
        List<Instr> instrs = Decode(fn);
        List<int> copies = [.. FindIntConstant(fn, instrs, 222).Select(m => m.Offset)];
        List<int> returns = [.. instrs.Where(i => i.Op == OpCode.Return).Select(i => i.Offset)];

        Assert.Equal(
            [new TryExitRange(copies[0], returns[0]), new TryExitRange(copies[1], returns[1])],
            fn.GetTryRegion(0).ExitRanges);
    }

    private static Pinned Pin(Chunk chunk) {
        string[] instructions = [.. Decode(chunk).Select(i => {
            string target = i.Op switch {
                OpCode.Jump or OpCode.JumpIfFalse or OpCode.JumpIfTrue => $" ->{JumpTarget(i)}",
                OpCode.Loop => $" ->{i.Offset + 3 - i.Arg}",
                _ => "",
            };
            return $"{i.Offset} {i.Op} {i.Arg}{target} @{chunk.GetLine(i.Offset)}";
        })];
        string[] constants = [.. Enumerable.Range(0, chunk.ConstantCount).Select(c => {
            GrobValue v = chunk.ReadConstant(c);
            return v.IsInt ? $"{c}: int {v.AsInt()}" : $"{c}: {v.Kind}";
        })];
        string lines = string.Join(",", Enumerable.Range(0, chunk.Count).Select(chunk.GetLine));
        string[] regions = [.. Enumerable.Range(0, chunk.TryRegionCount).Select(r => {
            TryRegion t = chunk.GetTryRegion(r);
            string exits = t.ExitRanges.Count == 0
                ? ""
                : " exits " + string.Join(",", t.ExitRanges.Select(x => $"{x.Start}..{x.End}"));
            return $"{t.StartOffset}..{t.EndOffset} finally {t.FinallyOffset} base {t.BaseSlot} end {t.TryEndOffset}{exits}";
        })];
        return new Pinned(instructions, constants, lines, regions);
    }

    [Fact]
    public void Break_CrossingFinallyHoldingTryFinally_CopiesTheNestedTryBeforeBreakJump() {
        Chunk chunk = CompileSource("""
            while (true) {
                try { break } finally {
                    try { y := 111 } finally { z := 222 }
                }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        // Neither try has a catch, so the break's is the only forward Jump.
        Instr breakJump = instrs.Single(i => i.Op == OpCode.Jump);

        AssertNestedTryCopiedBefore(chunk, instrs, breakJump.Offset);
    }

    [Fact]
    public void Continue_CrossingFinallyHoldingTryFinally_CopiesTheNestedTryBeforeContinueLoop() {
        Chunk chunk = CompileSource("""
            while (true) {
                try { continue } finally {
                    try { y := 111 } finally { z := 222 }
                }
            }
            """);

        List<Instr> instrs = Decode(chunk);
        // The continue's backward Loop precedes the loop's own closing Loop.
        Instr continueLoop = instrs.First(i => i.Op == OpCode.Loop);

        AssertNestedTryCopiedBefore(chunk, instrs, continueLoop.Offset);
    }

    [Fact]
    public void Return_CrossingTwoFinalliesEachHoldingTryFinally_CopiesInnerThenOuterBeforeReturn() {
        Chunk chunk = CompileSource("""
            fn f(): int {
                try {
                    try { return 1 } finally {
                        try { a := 111 } finally { b := 222 }
                    }
                } finally {
                    try { c := 333 } finally { d := 444 }
                }
            }
            """);

        List<Instr> topLevelInstrs = Decode(chunk);
        Chunk fnChunk = NamedFunctionChunk(chunk, topLevelInstrs, "f");
        List<Instr> fnInstrs = Decode(fnChunk);
        int firstReturn = fnInstrs.First(i => i.Op == OpCode.Return).Offset;
        int[] crossed = [.. new long[] { 111, 222, 333, 444 }
            .Select(marker => FindIntConstant(fnChunk, fnInstrs, marker).First().Offset)];
        List<int> regions = [.. fnInstrs
            .Where(i => i.Op == OpCode.TryBegin && i.Offset < firstReturn)
            .Select(i => i.Arg)];

        // The four markers' first copies are the crossed ones, in order, before Return.
        Assert.Equal([.. crossed.Order()], crossed);
        Assert.True(crossed[^1] < firstReturn, "every crossed copy runs before Return");
        // The two source trys, then a region for each crossed copy of a nested try.
        Assert.Equal(4, regions.Count);
        Assert.Equal(regions.Count, regions.Distinct().Count());
    }
}
