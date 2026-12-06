using System.Text.Json.Nodes;

namespace Grob.ReviewReplay.Tests;

/// <summary>
/// Builds GitHub API JSON in the shapes `gh api --paginate --slurp` returns: an array of
/// pages, each an array of objects. The comment bodies follow CodeRabbit's real format,
/// cut down from PR #297's first review.
/// </summary>
internal static class Fixtures {
    public const string Bot = "coderabbitai[bot]";
    public const string Base = "640b78ed2bfbe885204286b9d1bf1f6265579e3e";
    public const string First = "33e86b7df6b3b52d399f5acfb07c11d91313677a";
    public const string Second = "ebbec0891111111111111111111111111111aaaa";

    public static string CrBody(string severity, string category, string title, string prose) =>
        "<!-- coderabbit-ai-generated:v1 -->\n\n" +
        "**<picture><img src=\"https://storage.googleapis.com/coderabbit_public_assets/review-comment-icons-v1/amber-16.svg\" " +
        $"width=\"16\" height=\"16\" align=\"absmiddle\" alt=\"\"></picture> {severity}** · **{category}** · **Quick win**\n\n" +
        $"**{title}**\n\n{prose}\n\n<details>\n<summary>LanguageTool</summary>\nnoise\n</details>\n\n" +
        "<!-- ai-agent-prompt:start -->\n\n<details>\n<summary>Prompt to fix issue</summary>\nignored\n</details>\n";

    /// <summary>Sets the review a root comment was posted in (every root defaults to review 100).</summary>
    public static JsonObject InReview(this JsonObject root, long reviewId) {
        root["pull_request_review_id"] = reviewId;
        return root;
    }

    public static JsonObject Root(long id, string commit, string created, string path, int? line, string body, int? startLine = null) =>
        new() {
            ["id"] = id,
            ["pull_request_review_id"] = 100,
            ["user"] = new JsonObject { ["login"] = Bot },
            ["original_commit_id"] = commit,
            ["commit_id"] = Second,
            ["created_at"] = created,
            ["path"] = path,
            ["original_line"] = line,
            ["original_start_line"] = startLine,
            ["line"] = null,
            ["body"] = body,
        };

    public static JsonObject Reply(long id, long inReplyTo, string login, string body) =>
        new() {
            ["id"] = id,
            ["in_reply_to_id"] = inReplyTo,
            ["user"] = new JsonObject { ["login"] = login },
            ["original_commit_id"] = First,
            ["commit_id"] = First,
            ["created_at"] = "2026-11-22T19:00:00Z",
            ["path"] = "x",
            ["original_line"] = 1,
            ["body"] = body,
        };

    public static string ReviewBody(string from, string to, params string[] files) =>
        "**Actionable comments posted: 2**\n\n<details>\n<summary>Commits</summary>\n" +
        $"Reviewing files that changed from the base of the PR and between {from} and {to}.\n</details>\n\n" +
        $"<details>\n<summary><picture></picture> Files selected for processing: {files.Length}</summary>\n\n" +
        string.Concat(files.Select(f => $"* `{f}`\n")) + "\n</details>\n";

    public static JsonObject Review(string commit, string body, string login = Bot, long id = 100) =>
        new() { ["id"] = id, ["user"] = new JsonObject { ["login"] = login }, ["commit_id"] = commit, ["body"] = body };

    /// <summary>Wraps items as two pages, the way --slurp returns a paginated listing.</summary>
    public static string Pages(params JsonObject[] items) {
        var half = items.Length / 2;
        var first = new JsonArray(items.Take(half).Select(i => (JsonNode)i.DeepClone()).ToArray());
        var second = new JsonArray(items.Skip(half).Select(i => (JsonNode)i.DeepClone()).ToArray());
        return new JsonArray(first, second).ToJsonString();
    }
}
