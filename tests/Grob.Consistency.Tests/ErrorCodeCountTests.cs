using Grob.DriftCheck;
using Xunit;

namespace Grob.Consistency.Tests;

/// <summary>
/// Check 4.1.1 — error-code count agreement. The count stated in the registry,
/// the summary-index count and ErrorCatalog must all be the same number. This is
/// what closes the 86 / 94 / 98 / 99 stale-count class permanently (D-316).
/// </summary>
public sealed class ErrorCodeCountTests {
    // --- Negative proof: planted violations must fail with a clear message ---

    [Fact]
    public void Comparison_FailsWhenFooterTotalIsStale() {
        // The exact historical drift this gate exists to catch: footer said 99
        // while the catalog and index held 103.
        var result = ConsistencyChecks.CompareErrorCodeCount(
            summaryIndexCount: 103, catalogCount: 103, footerTotal: 99);

        Assert.False(result.Ok);
        Assert.Contains(result.Discrepancies, d => d.Contains("canonical total states 99") && d.Contains("103"));
    }

    [Fact]
    public void Comparison_FailsWhenSummaryIndexDisagreesWithCatalog() {
        var result = ConsistencyChecks.CompareErrorCodeCount(
            summaryIndexCount: 102, catalogCount: 103, footerTotal: 103);

        Assert.False(result.Ok);
        Assert.Contains(result.Discrepancies, d => d.Contains("summary index has 102") && d.Contains("103"));
    }

    // --- Positive proof: the reconciled corpus agrees ---

    [Fact]
    public void SummaryIndex_FooterTotal_AndCatalog_AllAgree() {
        var summary = ConsistencyChecks.ParseSummaryIndexCount(RepoPaths.ErrorCodes);
        var footer = ConsistencyChecks.ParseFooterTotal(RepoPaths.ErrorCodes);
        var catalog = ConsistencyChecks.ActualErrorCatalogCount();

        var result = ConsistencyChecks.CompareErrorCodeCount(summary, catalog, footer);

        Assert.True(result.Ok,
            $"Count drift: summary={summary}, footer={footer}, catalog={catalog}. " +
            string.Join("; ", result.Discrepancies));
    }

    [Fact]
    public void Corpus_HasTheExpectedLiveCountOf124() {
        // A standing anchor: if the count legitimately changes, this and the
        // canonical footer line move together, by intent, in the same change.
        // D-320 added E1103 (reserved identifier used as a binding name): 107 -> 108.
        // D-323 added E0303 (circular type dependency among top-level value bindings): 108 -> 109.
        // D-330 added E0012 (unknown field name) and E0013 (field default references sibling field): 109 -> 111.
        // Sprint 6C added E0206 (optional chaining in assignment target): 111 -> 112.
        // Sprint 7 Increment A added E0014 (throw operand is not a GrobError subtype)
        // and E5904 (unhandled exception reached the top level): 112 -> 114.
        // Sprint 7 Increment B added E0015 (catch type is not a GrobError subtype)
        // and E2213 (duplicate catch for the same type): 114 -> 116.
        // D-342 (Sprint 8 Increment A) added E1004 (namespace used as a value): 116 -> 117.
        // D-149 (Sprint 8 Increment D) added E0601 (invalid guid string literal): 117 -> 118.
        // D-376 (map-literal construction) added E0016 (duplicate key in map literal): 118 -> 119.
        // D-382 (correctness batch, runtime error taxonomy) added E5905 (result exceeds
        // maximum size) and E5906 (sort key type does not implement Comparable): 119 -> 121.
        // D-424 (R-01) removed E4202 (`param` after `param` block ends), whose condition is
        // a strict subset of E2202's once ordering enforcement lands: 121 -> 120. The number
        // is permanently burned and never reused (D-410's clarification of ADR-0017 for the
        // never-shipped pre-release case). This is the first removal, so it is also the
        // first time this anchor has moved downwards.
        // D-440 (the regex increment) minted E0602 (invalid regex pattern), specified by
        // D-432 Decision 5: 120 -> 121.
        // D-448 added E0017 (called value is not a function): 121 -> 122.
        // D-473 added E0207 (constant expression cannot be evaluated): 122 -> 123,
        // and E0018 (indexed value has no index): 123 -> 124.
        Assert.Equal(124, ConsistencyChecks.ActualErrorCatalogCount());
        Assert.Equal(124, ConsistencyChecks.ParseSummaryIndexCount(RepoPaths.ErrorCodes));
        Assert.Equal(124, ConsistencyChecks.ParseFooterTotal(RepoPaths.ErrorCodes));
    }
}
