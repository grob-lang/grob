using System.Globalization;

namespace Grob.ReviewReplay;

/// <summary>Command dispatch for the review-replay tool.</summary>
public static class Cli {
    private const string Usage = """
        usage: Grob.ReviewReplay <mine|convert|propose|score> [options]
          mine     --cache DIR --split split.json --out corpus.json
          convert  --stream FILE --out PR.ndjson --meta PR.meta.json --pr N --commit SHA --base SHA
                   --mode headless|subagent --seconds N --prompt P --model M --effort E
                   (refuses to overwrite an existing --out or --meta)
          propose  --corpus corpus.json --run-dir DIR --pr N [--window 5] [--skeleton]
          score    --corpus corpus.json --ledger ledger.json --run NAME --run-dir DIR
                   --set tuning|held-out|all [--out score.md]
        """;

    private const string CorpusAbout =
        "CodeRabbit's inline findings on the split PRs, mined by `Grob.ReviewReplay mine` from GitHub's " +
        "review-comment and review listings. Each PR's reviewedCommit and base come from CodeRabbit's first " +
        "review that left inline findings. Outcomes are the miner's proposals from our replies; ledger.json " +
        "overrides them where judged. Regenerate with tooling/review-replay/fetch.ps1; do not hand-edit.";

    /// <summary>Runs one command; returns the process exit code.</summary>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr) {
        if (args.Length == 0) {
            stderr.Write(Usage);
            return 2;
        }
        try {
            var options = Options.Parse(args[1..]);
            switch (args[0]) {
                case "mine":
                    Mine(options, stdout);
                    return 0;
                case "convert":
                    Convert(options, stdout);
                    return 0;
                case "propose":
                    Propose(options, stdout);
                    return 0;
                case "score":
                    ScoreRun(options, stdout);
                    return 0;
                default:
                    stderr.Write(Usage);
                    return 2;
            }
        } catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException
                                         or System.Text.Json.JsonException or UnauthorizedAccessException) {
            stderr.WriteLine(ex.Message);
            return 2;
        }
    }

    private static void Mine(Options o, TextWriter stdout) {
        var cache = o.Required("cache");
        var splitPath = o.Required("split");
        var outPath = o.Required("out");
        var split = Json.Read<Split>(File.ReadAllText(splitPath), "split");
        var prs = new List<CorpusPr>();
        var errors = new List<string>();
        foreach (var n in split.Tuning.Concat(split.HeldOut).Order()) {
            try {
                prs.Add(Miner.MinePr(n,
                    File.ReadAllText(Path.Join(cache, $"{n}.comments.json")),
                    File.ReadAllText(Path.Join(cache, $"{n}.reviews.json"))));
            } catch (Exception ex) when (ex is InvalidDataException or IOException) {
                errors.Add(ex.Message);
            }
        }
        if (errors.Count > 0) {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
        foreach (var pr in prs) {
            var r1 = pr.Findings.Where(f => f.Round == 1).ToList();
            stdout.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"#{pr.Number}: {r1.Count} round-1 of {pr.Findings.Count} findings, " +
                $"{r1.Count(f => f.Outcome == Outcomes.Fixed)} proposed fixed, " +
                $"{pr.Findings.Count(f => f.Severity.Length == 0)} without severity"));
        }
        var all = prs.SelectMany(p => p.Findings).ToList();
        stdout.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Total: {all.Count} findings, {all.Count(f => f.Severity.Length == 0)} without severity"));
        File.WriteAllText(outPath, Json.Write(new Corpus(CorpusAbout, "grob-lang/grob", split, prs)));
    }

    // Every option is resolved and every check made before either file is written, and a
    // write that fails removes the files this convert created, so a failed convert leaves no
    // half-written run behind. A judged run is never overwritten: the ledger's verdicts index
    // its reports by position.
    private static void Convert(Options o, TextWriter stdout) {
        var streamPath = o.Required("stream");
        var outPath = o.Required("out");
        var metaPath = o.Required("meta");
        var (pr, seconds) = (o.Int("pr"), o.Int("seconds"));
        var (commit, baseSha, mode) = (o.Required("commit"), o.Required("base"), o.Required("mode"));
        var (prompt, model, effort) = (o.Required("prompt"), o.Required("model"), o.Required("effort"));
        if (Array.Find([outPath, metaPath], File.Exists) is { } existing) {
            throw new IOException($"{existing} already exists; replay under a new run name, since the ledger's verdicts belong to the old file.");
        }
        var result = StreamConverter.Convert(File.ReadAllText(streamPath));
        var meta = new RunMeta(pr, commit, baseSha, mode, prompt, model, effort, seconds,
            result.CostUsd, result.Source, result.Reports.Count);
        try {
            File.WriteAllText(outPath, Ndjson.Write(result.Reports));
            File.WriteAllText(metaPath, Json.Write(meta));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Neither file existed before this convert (checked above), so any that exists now is
            // ours to remove. The existence check keeps a missing directory from replacing the
            // write's own error.
            foreach (var created in new[] { outPath, metaPath }.Where(File.Exists)) {
                File.Delete(created);
            }
            throw;
        }
        stdout.WriteLine($"{result.Reports.Count} finding(s) from {result.Source}");
    }

    private static void Propose(Options o, TextWriter stdout) {
        var number = o.Int("pr");
        var runDir = o.Required("run-dir");
        var window = o.Has("window") ? o.Int("window") : 5;
        var pr = ReadCorpus(o).Pr(number);
        var reports = Ndjson.Parse(File.ReadAllText(Path.Join(runDir, $"{number}.ndjson")));
        stdout.Write(o.Has("skeleton")
            ? Json.Write(Proposer.Skeleton(pr, reports, window))
            : Proposer.Render(pr, reports, window));
    }

    private static void ScoreRun(Options o, TextWriter stdout) {
        var corpus = ReadCorpus(o);
        var ledger = Json.Read<Ledger>(File.ReadAllText(o.Required("ledger")), "ledger");
        var runDir = o.Required("run-dir");
        var set = o.Required("set");
        IReadOnlyList<int> prs = set switch {
            "tuning" => corpus.Split.Tuning,
            "held-out" => corpus.Split.HeldOut,
            "all" => [.. corpus.Split.Tuning, .. corpus.Split.HeldOut],
            _ => throw new ArgumentException($"--set is tuning, held-out or all, not '{set}'."),
        };
        var reports = new Dictionary<int, IReadOnlyList<LocalReport>>();
        foreach (var n in prs) {
            var path = Path.Join(runDir, $"{n}.ndjson");
            if (File.Exists(path)) {
                reports[n] = Ndjson.Parse(File.ReadAllText(path));
            }
        }
        var markdown = Scorer.Score(corpus, ledger, o.Required("run"), prs, reports).ToMarkdown();
        stdout.Write(markdown);
        if (o.Has("out")) {
            File.WriteAllText(o.Required("out"), markdown);
        }
    }

    private static Corpus ReadCorpus(Options o) {
        const string name = "corpus";
        return Json.Read<Corpus>(File.ReadAllText(o.Required(name)), name);
    }

    // `--name value` pairs; a name followed by another name or nothing is a flag.
    private sealed class Options {
        private readonly Dictionary<string, string?> _values = new(StringComparer.Ordinal);

        public static Options Parse(string[] args) {
            var o = new Options();
            var i = 0;
            while (i < args.Length) {
                if (!args[i].StartsWith("--", StringComparison.Ordinal)) {
                    throw new ArgumentException($"unexpected argument '{args[i]}'.");
                }
                var hasValue = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
                o._values[args[i][2..]] = hasValue ? args[i + 1] : null;
                i += hasValue ? 2 : 1;
            }
            return o;
        }

        public bool Has(string name) => _values.ContainsKey(name);

        public string Required(string name) =>
            _values.TryGetValue(name, out var v)
                ? v ?? throw new ArgumentException($"--{name} needs a value.")
                : throw new ArgumentException($"missing --{name}.");

        public int Int(string name) =>
            int.TryParse(Required(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n
                : throw new ArgumentException($"--{name} is not a whole number.");
    }
}
