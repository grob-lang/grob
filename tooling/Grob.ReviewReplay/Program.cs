using Grob.ReviewReplay;

// Grob.ReviewReplay — scores a local review against CodeRabbit's past findings.
//
//   mine     GitHub listings for the split PRs -> corpus.json
//   convert  a headless `claude -p` stream -> CodeRabbit-CLI NDJSON and a meta record
//   propose  match candidates for one run on one PR, to build the ledger
//   score    corpus + ledger + a run's NDJSON -> recall, noise rates and valid extras
//
//   exit 0  done
//   exit 2  usage, input or validation error

return Cli.Run(args, Console.Out, Console.Error);

// CLI entry point: unit tests cover Cli.Run and every command behind it.
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage(
    Justification = "CLI entry point; unit tests cover Cli.Run and every command behind it.")]
internal partial class Program { protected Program() { } }
