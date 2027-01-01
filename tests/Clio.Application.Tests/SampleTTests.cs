using Clio.W3c;

namespace Clio.Application.Tests;

/// <summary>以既有解析器讀取寫出的檔案，再用契約的條件與手寫的對帳表核對。</summary>
public sealed class SampleTTests : IAsyncLifetime
{
    private static readonly SessionId Session = new(Guid.NewGuid());
    private static readonly AnalysisBaseline Everything = new(new(Session, SourceScope.All, UriFilter.Any), null);
    private static readonly AnalysisBaseline SecondMinute =
        Everything with { Period = new(SampleT.At("10:01:00"), SampleT.At("10:02:00")) };

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"clio-t-{Guid.NewGuid():N}");
    private readonly List<(int Source, W3cLogEntry Entry)> _entries = [];
    private readonly List<(int Source, W3cParseError Error)> _errors = [];

    public async Task InitializeAsync()
    {
        foreach (var (file, path) in SampleT.Files.Zip(SampleT.Write(_directory)))
        {
            await foreach (var result in new W3cLogParser().ParseFileAsync(path))
            {
                if (result is W3cLogEntry entry)
                {
                    _entries.Add((file.Id, entry));
                }
                else
                {
                    _errors.Add((file.Id, (W3cParseError)result));
                }
            }
        }
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public void A4_files_parse_into_eight_requests_and_one_issue()
    {
        Assert.Equal(SampleT.Rows.Select(r => (r.Source, r.Line, r.Ticks, (string?)r.Path, r.Status, r.Milliseconds, r.Sent, r.Received)),
            _entries.Select(e => (e.Source, e.Entry.LineNumber, e.Entry.Timestamp?.UtcTicks, e.Entry.GetValue("cs-uri-stem"),
                e.Entry.Status, e.Entry.TimeTakenMilliseconds, e.Entry.BytesSent, e.Entry.BytesReceived)));

        var (source, error) = Assert.Single(_errors);
        Assert.Equal(SampleT.Issue, (source, error.LineNumber, error.FieldName));
        Assert.Equal(W3cParseErrorKind.InvalidNumber, error.Kind);

        Assert.Equal(
            SampleT.Session(Session).Sources.Select(s => (s.RequestCount, s.IssueCount)),
            SampleT.Files.Select(f => (_entries.LongCount(e => e.Source == f.Id), _errors.LongCount(e => e.Source == f.Id))));
    }

    [Fact]
    public void A4_conditions_reproduce_the_reconciliation_table()
    {
        var timed = Everything with { Period = new(0, UtcTickRange.MaxEnd) };

        AssertTotals(SampleT.All, Everything, StatusFilter.Any);
        AssertTotals(SampleT.Timed, timed, StatusFilter.Any);
        AssertTotals(SampleT.SecondMinute, SecondMinute, StatusFilter.Any);
        AssertTotals(SampleT.SecondMinuteWeb01, Within(SecondMinute, "正式", "WEB01"), StatusFilter.Any);
        AssertTotals(SampleT.SecondMinuteWeb02, Within(SecondMinute, "正式", "WEB02"), StatusFilter.Any);
        AssertTotals(SampleT.SecondMinuteErrors, SecondMinute, StatusFilter.Class(5));
    }

    [Fact]
    public void A4_empty_matches_keep_their_baseline()
    {
        var expected = SampleT.SecondMinute with
        {
            Matches = 0, P95 = null, P95Samples = 0, Sent = null, SentSamples = 0, Received = null, ReceivedSamples = 0,
        };

        AssertTotals(expected, SecondMinute, StatusFilter.Code(404));
    }

    [Fact]
    public void A4_minutes_and_missing_time_match_the_sample()
    {
        var ticks = _entries.Select(e => e.Entry.Timestamp?.UtcTicks).ToList();
        var layout = BucketLayout.Create(ticks.Min(), ticks.Max())!;

        Assert.Equal(
            SampleT.Minutes.Select(m => (SampleT.At(m.Start), m.Requests)),
            Enumerable.Range(0, layout.Count).Select(i => (layout[i].Start, ticks.LongCount(t => t is { } v && layout.IndexOf(v) == i))));
        Assert.Equal(SampleT.MissingTime, ticks.LongCount(t => t is null));
    }

    private static AnalysisBaseline Within(AnalysisBaseline baseline, string environment, string host)
    {
        var group = SourceGroup.Create(SampleT.Session(Session).Sources, GroupDimension.Host)
            .Single(g => g.Key.Equals(new GroupKey.Host(environment, host)));
        var background = baseline.Background;
        return baseline with { Background = background with { Sources = background.Sources.Narrow(group.SourceIds) } };
    }

    /// <summary>以契約的條件逐列篩選已解析的內容。預期值來自任務書。</summary>
    private void AssertTotals(SampleTotals expected, AnalysisBaseline baseline, StatusFilter status)
    {
        var rows = _entries.Where(e => baseline.Background.Sources.Contains(e.Source)
            && baseline.Background.Uri.Matches(e.Entry.GetValue("cs-uri-stem"))
            && (baseline.Period is null || (e.Entry.Timestamp is { } time && baseline.Period.Contains(time.UtcTicks))))
            .Select(e => e.Entry).ToList();
        var matches = rows.Where(r => status.Matches(r.Status)).ToList();
        var times = matches.Where(r => r.TimeTakenMilliseconds is not null).Select(r => r.TimeTakenMilliseconds).Order().ToList();

        var summary = new AnalysisSummary(
            new(rows.Count, new(rows.Count(r => StatusFilter.Class(5).Matches(r.Status)), rows.Count(r => r.Status is not null))),
            new(matches.Count,
                new(times.Count == 0 ? null : times[(int)P95Latency.Rank(times.Count) - 1], times.Count),
                Total(matches.Select(r => r.BytesSent)),
                Total(matches.Select(r => r.BytesReceived))));

        Assert.Equal(
            new AnalysisSummary(
                new(expected.Requests, new(expected.ServerErrors, expected.WithStatus)),
                new(expected.Matches, new(expected.P95, expected.P95Samples),
                    new(expected.Sent, expected.SentSamples), new(expected.Received, expected.ReceivedSamples))),
            summary);

        static ByteTotal Total(IEnumerable<long?> values)
        {
            var known = values.OfType<long>().ToList();
            return known.Count == 0 ? ByteTotal.None : new(known.Aggregate((Int128)0, (sum, v) => sum + v), known.Count);
        }
    }
}
