namespace Grob.Integration.Tests.PublicSamples;

/// <summary>
/// The lesson check (D-475, D-476): the public samples gate's verdict on every <c>grob</c> block
/// under <c>docs/learn/</c>, the near-miss guard on every page and the placeholder guard of
/// <c>grob-learning-path.md</c> §3.2 and §9.2. A placeholder waits in one way, for its own feature:
/// a page whose <c>needs</c> names namespaces holds only blocks excused for them; a page whose
/// <c>needs</c> is empty holds only blocks carrying <c>blocked-by=</c> its own row. A written page
/// carries no excused and no blocked block. It returns findings and never throws for one: the
/// caller decides whether they fail (<see cref="LessonCheckReport"/>).
/// </summary>
internal static class LessonCheck {
    private const string TrailWrittenPage = "on a written page; a written lesson shows only code that runs";

    /// <summary>
    /// The closed list of placeholders that may hold no block: the tooling lesson, whose subject is
    /// the CLI, not Grob source (§3.2).
    /// </summary>
    public static IReadOnlyList<string> BlocklessPlaceholders { get; } = ["docs/learn/path/15-tooling.md"];

    /// <summary>Every finding across <paramref name="pages"/>, page by page, each prefixed with where it is.</summary>
    public static IReadOnlyList<string> Check(
            IEnumerable<(string Path, string Text)> pages, LessonRegister register, Func<string, SampleRun> run) =>
        [.. pages.SelectMany(page => CheckPage(page.Path, page.Text, register, run))];

    private sealed record JudgedBlock(
        SampleBlock Block, SampleMarkers Markers, IReadOnlyList<string> Excused, IReadOnlyList<string> Findings, bool Malformed) {
        /// <summary>
        /// The block does not run clean: excused, blocked or already reported as malformed or
        /// failing. A placeholder is due only when every block on it runs (§9.2).
        /// </summary>
        public bool IsWaiting => Findings.Count > 0 || Excused.Count > 0 || Markers.BlockedBy.Count > 0;
    }

    private static List<string> CheckPage(string path, string text, LessonRegister register, Func<string, SampleRun> run) {
        LessonFrontMatter frontMatter = LessonFrontMatter.Parse(text);
        List<JudgedBlock> blocks = [.. SampleExtractor.Extract(path, text).Select(b => Judge(b, register, run))];

        var findings = new List<string>();
        findings.AddRange(frontMatter.Problems.Select(p => $"{path}: {p}"));
        if (frontMatter.IsPlaceholder) {
            findings.AddRange(PlaceholderPageFindings(path, frontMatter, blocks, register).Select(f => $"{path}: {f}"));
        }
        findings.AddRange(SampleExtractor.NearMisses(path, text));

        bool pageWaits = blocks.Any(b => b.IsWaiting);
        foreach (JudgedBlock block in blocks) {
            findings.AddRange(block.Findings.Concat(GuardFindings(frontMatter, block, pageWaits))
                .Select(f => $"{block.Block.DisplayName}: {f}"));
        }
        return findings;
    }

    private static IEnumerable<string> GuardFindings(LessonFrontMatter frontMatter, JudgedBlock block, bool pageWaits) {
        if (block.Malformed) {
            return [];
        }
        return frontMatter.IsPlaceholder ? PlaceholderBlockFindings(frontMatter, block, pageWaits) : WrittenBlockFindings(block);
    }

    private static JudgedBlock Judge(SampleBlock block, LessonRegister register, Func<string, SampleRun> run) {
        SampleMarkers markers = InfoString.Parse(block.Info, register.Rows);
        if (markers.Problems.Count > 0) {
            return new JudgedBlock(block, markers, [], markers.Problems, Malformed: true);
        }

        SampleRun result = run(block.Source);
        string? verdict = SampleVerdict.Check(markers, result);
        return new JudgedBlock(block, markers, SampleVerdict.ExcusedSubjects(result), verdict is null ? [] : [verdict], Malformed: false);
    }

    private static IEnumerable<string> PlaceholderPageFindings(
            string path, LessonFrontMatter frontMatter, List<JudgedBlock> blocks, LessonRegister register) {
        IReadOnlyList<string> rows = register.OpenRowsNaming(path);
        if (frontMatter.WaitsFor is null) {
            yield return $"is a placeholder with no waits-for; name its own register row: {OwnRows(rows)}";
        } else if (!rows.Contains(frontMatter.WaitsFor)) {
            yield return $"waits for {frontMatter.WaitsFor}, but {OwnRows(rows)}";
        }

        // A malformed needs is reported by the front matter; only an absent one is reported here.
        if (!frontMatter.HasNeeds) {
            yield return "is a placeholder with no needs; list the unbuilt namespaces it waits for, " +
                "or write needs: [] when it waits for none";
        }

        if (blocks.Count == 0) {
            if (!BlocklessPlaceholders.Contains(path)) {
                yield return $"is a placeholder with no grob block; only {string.Join(" and ", BlocklessPlaceholders)} " +
                    "may wait without one, so add a block of the code the lesson will teach";
            }
        } else if (!blocks.Any(b => b.IsWaiting)) {
            yield return "is a placeholder, but no block on it is excused or blocked: what it waits for has landed, " +
                "so write the lesson at the next release sweep";
        }
    }

    private static IEnumerable<string> PlaceholderBlockFindings(LessonFrontMatter frontMatter, JudgedBlock block, bool pageWaits) {
        IReadOnlyList<string> blockedBy = block.Markers.BlockedBy;
        if (block.Markers.Fragment) {
            yield return "is a fragment on a placeholder page; a placeholder's blocks are complete programs";
        }
        if (frontMatter.WaitsFor is not null) {
            foreach (string row in blockedBy.Where(r => r != frontMatter.WaitsFor)) {
                yield return $"carries blocked-by={row} on a placeholder that waits for {frontMatter.WaitsFor}; " +
                    "a block waits only for its own page's row";
            }
        }

        // A page with no needs is reported once at page level; its blocks are not judged against it.
        if (frontMatter.Needs is not { } needs) {
            yield break;
        }
        string[] outside = [.. block.Excused.Except(needs, StringComparer.Ordinal)];
        if (outside.Length > 0) {
            yield return $"is excused for {Namespaces(outside)} on a placeholder whose needs is [{string.Join(", ", needs)}]; " +
                "a block waits only for its own page's namespaces";
        }
        if (needs.Count > 0 && blockedBy.Count > 0) {
            yield return $"carries blocked-by on a placeholder whose needs is [{string.Join(", ", needs)}]; " +
                "a page that waits for namespaces holds only blocks excused for them";
        }
        string marker = frontMatter.WaitsFor is { } ownRow ? $"blocked-by={ownRow}" : "blocked-by= the row its waits-for names";
        // A block that runs clean is reported only while another block waits: when none does,
        // the page-level finding says the lesson is due, and one line per block would repeat it.
        if (pageWaits && !block.IsWaiting) {
            yield return needs.Count > 0
                ? $"runs clean on a placeholder whose needs is [{string.Join(", ", needs)}]; " +
                  "a page that waits for namespaces holds only blocks excused for them"
                : $"runs clean on a placeholder whose needs is empty; a page that waits for its row holds only blocks carrying {marker}";
        }
        // A block that fails unmarked is still waiting, for the feature its marker should name.
        if (needs.Count == 0 && blockedBy.Count == 0 && block.IsWaiting) {
            yield return $"carries no blocked-by on a placeholder whose needs is empty; mark it {marker}";
        }
    }

    private static IEnumerable<string> WrittenBlockFindings(JudgedBlock block) {
        if (block.Excused.Count > 0) {
            yield return $"is excused for {Namespaces(block.Excused)} {TrailWrittenPage}";
        }
        foreach (string row in block.Markers.BlockedBy) {
            yield return $"carries blocked-by={row} {TrailWrittenPage}";
        }
    }

    private static string OwnRows(IReadOnlyList<string> rows) => rows.Count switch {
        0 => "no open row's completion criterion names this page",
        1 => $"the open row whose completion criterion names this page is {rows[0]}",
        _ => $"the open rows whose completion criterion names this page are {Join(rows)}",
    };

    private static string Namespaces(IEnumerable<string> names) => Join([.. names.Select(n => $"`{n}`")]);

    /// <summary>A list in prose: <c>a</c>, <c>a and b</c>, <c>a, b and c</c>.</summary>
    private static string Join(IReadOnlyList<string> items) =>
        items.Count == 1 ? items[0] : $"{string.Join(", ", items.Take(items.Count - 1))} and {items[^1]}";
}
