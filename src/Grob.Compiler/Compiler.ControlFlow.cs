using Grob.Compiler.Ast;
using Grob.Core;

namespace Grob.Compiler;

public sealed partial class Compiler {
    // -----------------------------------------------------------------------
    // while / break / continue  (Sprint 4 Increment B)
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    /// <remarks>
    /// Compiles a <c>while</c> statement using the loop-context stack and the
    /// backward-jump <see cref="EmitLoop"/> helper:
    /// <list type="number">
    ///   <item><description>Record <c>loopStart</c> (the chunk offset of the first
    ///     condition byte) and push a new <see cref="LoopContext"/>.</description></item>
    ///   <item><description>Emit the condition expression.</description></item>
    ///   <item><description>Emit <see cref="OpCode.JumpIfFalse"/> (forward, backpatched)
    ///     to exit the loop when the condition is false.</description></item>
    ///   <item><description>Emit the body.  <see cref="VisitBlock"/> handles <c>PopN</c>
    ///     for locals declared inside the body on the normal exit path.</description></item>
    ///   <item><description>Emit <see cref="OpCode.Loop"/> (backward to <c>loopStart</c>)
    ///     to re-evaluate the condition.</description></item>
    ///   <item><description>Patch the exit <see cref="OpCode.JumpIfFalse"/> to
    ///     land here (the first instruction past the loop).</description></item>
    ///   <item><description>Pop the loop context and backpatch every recorded
    ///     <c>break</c> jump to the same exit target.</description></item>
    /// </list>
    /// </remarks>
    public override object? VisitWhile(WhileStmt node) {
        int line = node.Range.Start.Line;

        // Record the loop top: the first byte of the condition expression.
        int loopStart = _chunk.Count;

        // Push a loop context so that break/continue inside the body resolve here.
        var ctx = new LoopContext(continueTarget: loopStart, baseSlot: _nextSlot);
        _loopContexts.Push(ctx);

        // Evaluate the condition; JumpIfFalse pops it and exits when false.
        Visit(node.Condition);
        int exitJump = EmitJump(OpCode.JumpIfFalse, line);

        // Body — VisitBlock opens a scope, emits body statements, emits PopN on normal exit.
        Visit(node.Body);

        // End of body: jump back to the condition.
        EmitLoop(loopStart, line);

        // Patch the exit jump to land here (first instruction after the loop).
        PatchJump(exitJump);

        // Pop the loop context and patch all break jumps to the same exit target.
        _loopContexts.Pop();
        foreach (int breakSite in ctx.BreakSites)
            PatchJump(breakSite);

        return null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Emits a forward <see cref="OpCode.Jump"/> that exits the innermost loop,
    /// after popping any locals declared inside the loop body above this point.
    /// The jump site is recorded on the current <see cref="LoopContext"/> and
    /// backpatched when the loop closes in <see cref="VisitWhile"/> (or the
    /// equivalent for...in lowering in Increment C).
    /// </remarks>
    public override object? VisitBreak(BreakStmt node) {
        if (_loopContexts.Count == 0)
            throw new GrobInternalException(
                "break outside loop reached the compiler. The type checker should have rejected this source.");

        LoopContext ctx = _loopContexts.Peek();
        int line = node.Range.Start.Line;

        // Run the finally of every try/finally nested inside the loop being broken
        // out of, innermost first, before the loop-scope cleanup and jump (D-275).
        EmitCrossedFinallies();

        // Pop locals declared inside the loop above this break — they are not
        // cleaned up by VisitBlock because the break jumps past the block exit.
        // Closing captured upvalues here too keeps a break-with-capture correct.
        EmitScopeCleanup(LocalsAboveBaseSlot(ctx.BaseSlot), line);

        // Forward jump; patch site is recorded and resolved when the loop closes.
        int site = EmitJump(OpCode.Jump, line);
        ctx.RecordBreak(site);
        return null;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Jumps backward to the loop's continue target via <see cref="OpCode.Loop"/>,
    /// after popping any locals declared inside the loop body above this point.
    /// For <c>while</c> the target is the loop top (the condition).  The target is
    /// taken from <see cref="LoopContext.ContinueTarget"/> rather than hard-coded,
    /// so the <c>for...in</c> lowering in Increment C can point <c>continue</c> at
    /// the increment step instead.
    /// </remarks>
    public override object? VisitContinue(ContinueStmt node) {
        if (_loopContexts.Count == 0)
            throw new GrobInternalException(
                "continue outside loop reached the compiler. The type checker should have rejected this source.");

        LoopContext ctx = _loopContexts.Peek();
        int line = node.Range.Start.Line;

        // Run the finally of every try/finally nested inside the loop being
        // continued, innermost first, before the loop-scope cleanup and jump (D-275).
        EmitCrossedFinallies();

        // Pop locals declared inside the loop above this continue — they are not
        // cleaned up by VisitBlock because the continue jumps past the block exit.
        // Closing captured upvalues here too keeps a continue-with-capture correct.
        EmitScopeCleanup(LocalsAboveBaseSlot(ctx.BaseSlot), line);

        if (ctx.HasForwardContinue) {
            // for...in: the increment step sits after the body, so continue must
            // forward-jump to it. The site is backpatched in VisitForIn.
            int site = EmitJump(OpCode.Jump, line);
            ctx.RecordContinue(site);
        } else {
            // while: continue re-evaluates the condition at the loop top.
            EmitLoop(ctx.ContinueTarget, line);
        }
        return null;
    }

    // -----------------------------------------------------------------------
    // for...in  (Sprint 4 Increment C)
    //
    // Every form lowers to the while machine over the Increment B loop-context
    // model. The synthetic iteration locals (counter, limit, step, keys array,
    // map) live in a scope spanning the loop; the visible iteration variables
    // (item, k, v) are re-bound in a fresh body scope each iteration so they are
    // immutable per-iteration bindings. 'continue' targets the increment step via
    // a forward jump (HasForwardContinue) so the counter always advances.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override object? VisitForIn(ForInStmt node) {
        int line = node.Range.Start.Line;

        // The iteration locals must be stack locals even at top level, so a scope
        // is opened for them. GetLocal/SetLocal/IncrementInt then address them.
        _localScopes.Push([]);
        int forScopeBase = _nextSlot;

        if (node.Iterable is NumericRangeExpr range)
            EmitRangeForIn(node, range, line);
        else if (GetExprType(node.Iterable) == GrobType.Map)
            EmitMapForIn(node, line);
        else
            EmitArrayForIn(node, line);

        _localScopes.Pop();
        _nextSlot = forScopeBase;
        return null;
    }

    /// <summary>
    /// Numeric-range lowering. The counter is the visible loop variable, held in a
    /// for-scope local; the end bound and optional step are synthetic for-scope
    /// locals. Ascending iteration compares with <c>&lt;=</c> (inclusive) and steps
    /// by <c>++</c> or <c>+= step</c>; a negative literal step compares with
    /// <c>&gt;=</c> and steps by <c>+= step</c>.
    /// </summary>
    private void EmitRangeForIn(ForInStmt node, NumericRangeExpr range, int line) {
        Visit(range.Start);
        int counter = DeclareLocalSlot(node.Variables[0]);
        Visit(range.End);
        int limit = DeclareLocalSlot("$hi");

        bool descending = IsNegativeStepLiteral(range.Step);
        bool hasStep = range.Step is not null;
        int stepSlot = -1;
        if (hasStep) {
            Visit(range.Step!);
            stepSlot = DeclareLocalSlot("$step");
        }

        int syntheticCount = hasStep ? 3 : 2;
        OpCode compare = descending ? OpCode.GreaterEqualInt : OpCode.LessEqualInt;

        EmitForInLoop(node, syntheticCount, line,
            emitCondition: () => {
                EmitGetLocal(counter, line);
                EmitGetLocal(limit, line);
                _chunk.WriteOpCode(compare, line);
            },
            emitIteratorBindings: () => { /* counter is the visible variable */ },
            emitIncrement: () => {
                if (hasStep) {
                    EmitGetLocal(counter, line);
                    EmitGetLocal(stepSlot, line);
                    _chunk.WriteOpCode(OpCode.AddInt, line);
                    EmitSetLocal(counter, line);
                } else {
                    EmitIncrementLocal(counter, line);
                }
            });
    }

    /// <summary>
    /// Array lowering for both the single form (<c>for item in arr</c>) and the
    /// index form (<c>for i, item in arr</c>). D-383: the element sequence is
    /// snapshotted into a synthetic local at loop entry (the internal
    /// <c>$snapshot</c> property, a shallow <see cref="GrobArray"/> copy) and the
    /// loop iterates the copy, not the live array — a live re-read of
    /// <c>arr.length</c> let an appending body iterate unboundedly and a removing
    /// body end early. A synthetic counter drives <c>i &lt; snapshot.length</c>;
    /// <c>item</c> is re-bound from <c>snapshot[i]</c> each iteration. In the index
    /// form the counter is the visible <c>i</c>.
    /// </summary>
    private void EmitArrayForIn(ForInStmt node, int line) {
        bool indexForm = node.Variables.Count == 2;
        Visit(node.Iterable);
        EmitGetProperty("$snapshot", line);
        int snapshot = DeclareLocalSlot("$snapshotArr");

        EmitConstant(GrobValue.FromInt(0L), line);
        int counter = DeclareLocalSlot(indexForm ? node.Variables[0] : "$i");
        string itemName = indexForm ? node.Variables[1] : node.Variables[0];

        EmitForInLoop(node, syntheticCount: 2, line,
            emitCondition: () => {
                EmitGetLocal(counter, line);
                EmitGetLocal(snapshot, line);
                EmitGetProperty("length", line);
                _chunk.WriteOpCode(OpCode.LessInt, line);
            },
            emitIteratorBindings: () => {
                EmitGetLocal(snapshot, line);
                EmitGetLocal(counter, line);
                _chunk.WriteOpCode(OpCode.GetIndex, line);
                DeclareLocalSlot(itemName);
            },
            emitIncrement: () => EmitIncrementLocal(counter, line));
    }

    /// <summary>
    /// Map lowering (<c>for k, v in m</c>). D-383: both the insertion-order keys
    /// array and the insertion-order values array are materialised once into
    /// for-scope locals before the loop — the parallel, index-aligned snapshot the
    /// map's own <c>keys</c>/<c>values</c> properties already produce — and the
    /// counter walks them. Each iteration binds <c>k = keys[i]</c> then
    /// <c>v = values[i]</c>, both from the entry-time snapshot rather than a live
    /// map read: a live <c>v = m[k]</c> let a key removed mid-loop degrade its
    /// value to <c>nil</c>, unsound against <c>v</c>'s non-nullable binding
    /// (D-374).
    /// </summary>
    private void EmitMapForIn(ForInStmt node, int line) {
        Visit(node.Iterable);
        int map = DeclareLocalSlot("$map");

        EmitGetLocal(map, line);
        EmitGetProperty("keys", line); // materialise the keys array exactly once
        int keys = DeclareLocalSlot("$keys");

        EmitGetLocal(map, line);
        EmitGetProperty("values", line); // materialise the values array exactly once
        int values = DeclareLocalSlot("$values");

        EmitConstant(GrobValue.FromInt(0L), line);
        int counter = DeclareLocalSlot("$i");

        string keyName = node.Variables[0];
        string valueName = node.Variables[1];

        EmitForInLoop(node, syntheticCount: 4, line,
            emitCondition: () => {
                EmitGetLocal(counter, line);
                EmitGetLocal(keys, line);
                EmitGetProperty("length", line);
                _chunk.WriteOpCode(OpCode.LessInt, line);
            },
            emitIteratorBindings: () => {
                EmitGetLocal(keys, line);
                EmitGetLocal(counter, line);
                _chunk.WriteOpCode(OpCode.GetIndex, line);
                DeclareLocalSlot(keyName);

                EmitGetLocal(values, line);
                EmitGetLocal(counter, line);
                _chunk.WriteOpCode(OpCode.GetIndex, line);
                DeclareLocalSlot(valueName);
            },
            emitIncrement: () => EmitIncrementLocal(counter, line));
    }

    /// <summary>
    /// The shared while machine for every <c>for...in</c> form. Emits the
    /// condition, the body (in its own scope so per-iteration bindings are popped),
    /// the increment step (the <c>continue</c> target) and the backward loop jump,
    /// then patches the exit and the recorded <c>break</c> sites and pops the
    /// synthetic for-scope locals.
    /// </summary>
    private void EmitForInLoop(
        ForInStmt node, int syntheticCount, int line,
        Action emitCondition, Action emitIteratorBindings, Action emitIncrement) {
        // Base slot for break/continue cleanup: just above the synthetic locals.
        int baseSlot = _nextSlot;
        var ctx = new LoopContext(continueTarget: 0, baseSlot: baseSlot, hasForwardContinue: true);
        _loopContexts.Push(ctx);

        int loopStart = _chunk.Count;
        emitCondition();
        int exitJump = EmitJump(OpCode.JumpIfFalse, line);

        // Body scope: iterator variables plus any body locals, popped each iteration.
        _localScopes.Push([]);
        emitIteratorBindings();
        foreach (Statement stmt in node.Body.Statements) Visit(stmt);
        List<LocalVar> bodyScope = _localScopes.Pop();
        if (bodyScope.Count > 0) {
            EmitScopeCleanup(bodyScope, line);
            _nextSlot -= bodyScope.Count;
        }

        // Increment step — the continue target. Backpatch every continue jump here.
        foreach (int site in ctx.ContinueSites) PatchJump(site);
        emitIncrement();
        EmitLoop(loopStart, line);

        // Exit — condition-false and break both land here, before the synthetic pop.
        PatchJump(exitJump);
        _loopContexts.Pop();
        foreach (int site in ctx.BreakSites) PatchJump(site);

        if (syntheticCount > 0) {
            // The synthetic for-scope holds the iteration locals — including the
            // visible range counter / index, which a body lambda may capture — so
            // close any captured upvalue rather than blindly popping.
            EmitScopeCleanup(_localScopes.Peek(), line);
            _nextSlot -= syntheticCount;
        }
    }

    /// <summary>
    /// Declares a stack local at the next free slot, recording it in the current
    /// scope so name lookups resolve it. The value is expected to already be on the
    /// top of the operand stack — that stack position is the slot.
    /// </summary>
    private int DeclareLocalSlot(string name) {
        if ((uint)_nextSlot > byte.MaxValue)
            throw new GrobInternalException(
                $"Local slot overflow declaring '{name}' in for...in lowering.");
        int slot = _nextSlot++;
        _localScopes.Peek().Add(new LocalVar(name, slot));
        return slot;
    }

    /// <summary>
    /// Collects every open local at or above <paramref name="baseSlot"/> across all
    /// live scopes — the set a <c>break</c> or <c>continue</c> discards when it jumps
    /// out of one or more nested block scopes. Used to drive
    /// <see cref="EmitScopeCleanup"/> so captured locals are closed on the early-exit
    /// path as well as the normal one.
    /// </summary>
    private List<LocalVar> LocalsAboveBaseSlot(int baseSlot) {
        var leaving = new List<LocalVar>();
        foreach (List<LocalVar> scope in _localScopes)
            foreach (LocalVar local in scope)
                if (local.Slot >= baseSlot) leaving.Add(local);
        return leaving;
    }

    /// <summary>
    /// Re-emits the finally body of every enclosing try that a <c>break</c> or
    /// <c>continue</c> to the innermost loop crosses — those pushed while the target loop
    /// was already on the stack — innermost to outermost (D-275). A try the loop is nested
    /// inside (pushed before the loop) is not crossed and is skipped. The finally bodies
    /// run while the try-body locals are still live, before the loop-scope cleanup pops
    /// them.
    /// </summary>
    private void EmitCrossedFinallies() {
        int loopDepth = _loopContexts.Count;
        // Stack enumeration is top-first, i.e. innermost try first; a try outside the
        // loop ends the crossed set.
        EmitExitCopies(_openTries.ToArray().TakeWhile(t => t.LoopDepthAtPush >= loopDepth));
    }

    /// <summary>
    /// Emits the finally copy of each try in <paramref name="crossed"/>, innermost first,
    /// for an early exit whose transfer instruction the caller emits next (D-275), and
    /// records on each the stretch from where the exit leaves it to that transfer (R-114,
    /// D-472). A try leaves at its own copy's first instruction; one with no finally
    /// leaves where the next copy outward begins. A try with nothing emitted after it is
    /// left records no range. <paramref name="crossed"/> is a snapshot: a finally body
    /// holding a try pushes and pops its own entry on <see cref="_openTries"/> while it
    /// compiles (R-81).
    /// </summary>
    private void EmitExitCopies(IEnumerable<OpenTry> crossed) {
        var left = new List<(OpenTry Try, int Start)>();
        foreach (OpenTry open in crossed) {
            left.Add((open, _chunk.Count));
            if (open.FinallyBody is not null) Visit(open.FinallyBody);
        }

        int end = _chunk.Count;
        foreach ((OpenTry open, int start) in left.Where(l => l.Start < end))
            open.ExitRanges.Add(new TryExitRange(start, end));
    }

    private void EmitGetLocal(int slot, int line) {
        _chunk.WriteOpCode(OpCode.GetLocal, line);
        _chunk.WriteByte(ToByteOperand(slot, "local slot"), line);
    }

    private void EmitSetLocal(int slot, int line) {
        _chunk.WriteOpCode(OpCode.SetLocal, line);
        _chunk.WriteByte(ToByteOperand(slot, "local slot"), line);
    }

    private void EmitIncrementLocal(int slot, int line) {
        _chunk.WriteOpCode(OpCode.IncrementInt, line);
        _chunk.WriteByte(ToByteOperand(slot, "local slot"), line);
    }

    private void EmitGetProperty(string name, int line) {
        int nameIdx = GetOrCreateGlobalNameIndex(name);
        _chunk.WriteOpCode(OpCode.GetProperty, line);
        _chunk.WriteByte(ToByteOperand(nameIdx, "property name"), line);
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="step"/> is a negative
    /// integer literal — written as a unary minus over an int literal, the only
    /// form the parser produces for a negative number.
    /// </summary>
    private static bool IsNegativeStepLiteral(Expression? step) =>
        step is UnaryExpr { Operator: UnaryOperator.Negate, Operand: IntLiteralExpr };

    // -----------------------------------------------------------------------
    // select / case  (Sprint 4 Increment D)
    //
    // An equality ladder over A's conditional-jump machinery. The subject is
    // evaluated once into a synthetic local; each case re-fetches it, compares
    // with Equal, and JumpIfFalse skips to the next test. A matched body ends with
    // an unconditional Jump to the select exit (first-match, no fall-through). A
    // multi-value case ORs several Equal tests to one body via a Jump-to-body on
    // each non-final pattern. 'default' is the fall-through tail. select pushes no
    // loop context, so 'continue' inside a case resolves to an enclosing loop and
    // 'break' inside a case was already rejected by the type checker (E2211, D-315).
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    public override object? VisitSelect(SelectStmt node) {
        int line = node.Range.Start.Line;

        // The subject lives in a synthetic local for the duration of the ladder, so
        // each pattern test can re-load it. A scope is opened so GetLocal addresses it.
        _localScopes.Push([]);
        int scopeBase = _nextSlot;
        Visit(node.Subject);
        int subjectSlot = DeclareLocalSlot("$subject");

        // Body-terminating jumps, all patched to the select exit once it is known.
        var endJumps = new List<int>();

        foreach (CaseClause clause in node.Cases) {
            // OR-jumps for a multi-value case — each non-final pattern that matches
            // jumps to the shared body.
            var orJumps = new List<int>();
            int nextCaseJump = -1;

            for (int i = 0; i < clause.Patterns.Count; i++) {
                EmitGetLocal(subjectSlot, line);
                Visit(clause.Patterns[i]);
                _chunk.WriteOpCode(OpCode.Equal, line);

                if (i < clause.Patterns.Count - 1) {
                    int notEqual = EmitJump(OpCode.JumpIfFalse, line); // try the next pattern
                    orJumps.Add(EmitJump(OpCode.Jump, line));          // matched -> shared body
                    PatchJump(notEqual);
                } else {
                    // Final pattern: a miss skips the whole case to the next test/tail.
                    nextCaseJump = EmitJump(OpCode.JumpIfFalse, line);
                }
            }

            // Shared body: every OR-jump and the final-pattern fall-through land here.
            foreach (int site in orJumps) PatchJump(site);
            Visit(clause.Body);
            endJumps.Add(EmitJump(OpCode.Jump, line)); // exit the select after the body

            // The next case (or the tail) starts here.
            PatchJump(nextCaseJump);
        }

        // 'default' runs only when no case matched — the fall-through tail.
        if (node.Default is not null) Visit(node.Default);

        // Every matched body converges here, as does the no-match fall-through.
        foreach (int site in endJumps) PatchJump(site);

        // Discard the synthetic subject local.
        _chunk.WriteOpCode(OpCode.PopN, line);
        _chunk.WriteByte(ToByteOperand(1, "select subject pop"), line);
        _localScopes.Pop();
        _nextSlot = scopeBase;
        return null;
    }

    // -----------------------------------------------------------------------
    // if / else if / else
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    /// <remarks>
    /// Compiles an <c>if</c> statement using forward-jump backpatching (EmitJump / PatchJump):
    /// <list type="number">
    ///   <item><description>Emit the condition.</description></item>
    ///   <item><description>Emit <see cref="OpCode.JumpIfFalse"/> with a placeholder offset
    ///     to skip the then-block.  JumpIfFalse pops the condition.</description></item>
    ///   <item><description>Emit the then-block body.</description></item>
    ///   <item><description>If there is an else clause, emit an unconditional
    ///     <see cref="OpCode.Jump"/> to skip the else-block, patch the false-jump to the
    ///     else-block start, emit the else-block (which may itself be another
    ///     <c>IfStmt</c> for <c>else if</c> chains), then patch the exit jump.</description></item>
    ///   <item><description>If there is no else clause, patch the false-jump immediately
    ///     after the then-block.</description></item>
    /// </list>
    /// <para>
    /// <c>else if</c> chains are nested <see cref="IfStmt"/> nodes in the
    /// <see cref="IfStmt.Else"/> field.  The recursive visit call handles
    /// them naturally; each arm contributes its own pair of jumps.
    /// </para>
    /// </remarks>
    public override object? VisitIf(IfStmt node) {
        int line = node.Range.Start.Line;

        // Emit condition; JumpIfFalse pops and jumps when false.
        Visit(node.Condition);
        int falseJump = EmitJump(OpCode.JumpIfFalse, line);

        // Then-block.
        Visit(node.Then);

        if (node.Else is not null) {
            // Unconditional jump at the end of the then-block to skip the else-block.
            int exitJump = EmitJump(OpCode.Jump, line);

            // Patch the false-jump to land here (start of else-block).
            PatchJump(falseJump);

            // Else-block or nested IfStmt (else if).
            Visit(node.Else);

            // Patch the exit jump to land here (past the else-block).
            PatchJump(exitJump);
        } else {
            // No else: patch the false-jump to land immediately after the then-block.
            PatchJump(falseJump);
        }

        return null;
    }

    // -----------------------------------------------------------------------
    // try / catch / finally (Sprint 7 Increments B and C).
    //
    // Finally (D-275/D-332-provisional): the OpCode enum is closed (no
    // Leave/EndFinally), so a finally body's bytecode is genuinely recompiled
    // — Visit(node.Finally) is called again — at every site that leaves the
    // region, rather than shared as a single jump target. This method emits
    // ONE such copy: at the normal-completion convergence point below (the
    // existing exitJumps target), which already covers both normal try
    // completion and normal catch completion (§27 "when it runs", items 1 and
    // 3) since both already land there. The return/break/continue emission
    // chains (each a separate re-visit of node.Finally at its own site) and
    // the VM's finallyOffset exceptional-path arm are not this method's job.
    // -----------------------------------------------------------------------

    /// <inheritdoc/>
    /// <remarks>
    /// Emits the try body between <see cref="OpCode.TryBegin"/> (operand: handler-table
    /// index) and a backpatched <see cref="OpCode.Jump"/> that skips the catch bodies on
    /// normal completion, then each catch body in source order, then — when a
    /// <c>finally</c> is present — its compiled copy at the convergence point, then
    /// <see cref="OpCode.TryEnd"/>. The handler-table entry recording the region's bounds,
    /// ordered handlers and <see cref="TryRegion.FinallyOffset"/> is filled in once every
    /// offset is known — two-phase, like a forward jump. <see cref="OpCode.TryBegin"/>/
    /// <see cref="OpCode.TryEnd"/> are structural markers only; the VM's
    /// <see cref="OpCode.Throw"/> arm does all the matching, driven entirely by the
    /// handler table. The program is already type-checked by the time the compiler sees
    /// it, so every catch type here is guaranteed to be a valid, non-duplicate
    /// <c>GrobError</c> hierarchy member in legal source-order position —
    /// E2204/E2205/E0015/E2213/E2206/E2207 never reach emission.
    /// </remarks>
    public override object? VisitTry(TryStmt node) {
        int line = node.Range.Start.Line;
        // A try is a statement, so the slots live here are exactly the stack's height
        // above the frame base: the VM trims to it before a finally runs on the throw
        // path (D-455), as a catch binding already lands on it.
        int baseSlot = _nextSlot;

        int regionIndex = _chunk.AddTryRegion();
        _chunk.WriteOpCode(OpCode.TryBegin, line);
        _chunk.WriteByte(ToByteOperand(regionIndex, "try region index"), line);

        // Push this try so that a return/break/continue inside the try body OR a catch
        // body re-emits its finally (if any) before it transfers (D-275) and records
        // where it leaves the try (D-472). It guards both — a return from a catch runs
        // the finally too — so it is popped only after the catch bodies are compiled,
        // just before the normal-completion convergence copy below.
        var open = new OpenTry(node.Finally, _loopContexts.Count);
        _openTries.Push(open);

        int startOffset = _chunk.Count;
        Visit(node.Body);
        int endOffset = _chunk.Count;

        // Every exit from the try/catch converges on TryEnd: the try body's
        // normal completion (skip all catches) and each matched catch body's
        // normal completion (skip the *remaining* catches). Without the per-body
        // exit jumps, a matched non-last catch would fall straight into the next
        // catch's bytecode. Same "N bodies, one exit" shape as VisitSelect.
        var exitJumps = new List<int>();
        if (node.Catches.Count > 0) exitJumps.Add(EmitJump(OpCode.Jump, line));

        var handlers = new List<CatchHandler>(node.Catches.Count);
        for (int i = 0; i < node.Catches.Count; i++) {
            handlers.Add(CompileCatchClause(node.Catches[i]));
            if (i < node.Catches.Count - 1) exitJumps.Add(EmitJump(OpCode.Jump, line));
        }

        foreach (int site in exitJumps) PatchJump(site);

        // The guarded region ends here; a transfer from within the finally body itself
        // is banned (E2207), so pop before emitting the convergence copy.
        _openTries.Pop();

        int finallyOffset = -1;
        if (node.Finally is not null) {
            finallyOffset = _chunk.Count;
            Visit(node.Finally);
        }

        // A finally that a throw runs ends here, in its own frame (D-457).
        int tryEndOffset = _chunk.Count;
        _chunk.WriteOpCode(OpCode.TryEnd, node.Range.End.Line);

        _chunk.SetTryRegion(regionIndex,
            new TryRegion(startOffset, endOffset, handlers, finallyOffset, baseSlot, tryEndOffset) {
                ExitRanges = [.. open.ExitRanges],
            });
        return null;
    }

    /// <summary>
    /// Compiles one catch clause body and returns its resolved <see cref="CatchHandler"/>.
    /// The binding occupies a scope of its own — mirroring a lambda parameter scope —
    /// so its slot is freed on this clause's own exit; every catch clause on the same
    /// region therefore reuses the same slot number, which is correct because exactly
    /// one handler ever runs per throw (D-274). No value is pushed for the binding at
    /// compile time: the VM writes the thrown value into the slot directly before
    /// jumping to <see cref="CatchHandler.HandlerOffset"/> — the binding is "declared"
    /// by the runtime unwind, not by executed bytecode.
    /// </summary>
    private CatchHandler CompileCatchClause(CatchClause c) {
        _localScopes.Push([]);
        int bindingSlot = DeclareLocalSlot(c.ExceptionVariable!);

        int handlerOffset = _chunk.Count;
        Visit(c.Body);

        List<LocalVar> scope = _localScopes.Pop();
        EmitScopeCleanup(scope, c.Range.End.Line);
        _nextSlot -= scope.Count;

        IReadOnlyList<string> matchTypeNames = c.ExceptionType is null
            ? []
            : ExceptionHierarchy.AllNames.Where(n => ExceptionHierarchy.IsSubtypeOf(n, c.ExceptionType.Name)).ToArray();

        return new CatchHandler(matchTypeNames, IsCatchAll: c.ExceptionType is null, handlerOffset, bindingSlot);
    }
}
