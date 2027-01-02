using System.Collections;
using System.Net;

namespace Clio.Application.Tests;

/// <summary>005A A1、A2、A4 的契約。</summary>
public sealed class ExportTests
{
    private const string Secret = "SECRET-7f3a";
    private static readonly SessionId Id = new(Guid.NewGuid());
    private static readonly ExportScope Requests = ExportScope.Requests(Id, SourceScope.All);
    private static readonly ExportScope Issues = ExportScope.Issues(Id, SourceScope.All);

    private static ExportRequest Create(ExportScope scope, params ExportField[] fields)
    {
        Assert.True(ExportRequest.TryCreate(scope, fields, ExportFormat.Csv, out var request, out var error));
        Assert.Null(error);
        return request;
    }

    private static ExportRequestError? Reject(ExportScope scope, ExportFormat format, params ExportField[] fields)
    {
        Assert.False(ExportRequest.TryCreate(scope, fields, format, out var request, out var error));
        Assert.Null(request);
        return error;
    }

    [Fact]
    public void A1_scopes_keep_dataset_session_order_and_conditions()
    {
        var criteria = new AnalysisCriteria(
            new(new(Id, SourceScope.Of([2]), UriFilter.Exactly("/pay")), new(1, 2)), StatusFilter.Class(5));

        var requests = Assert.IsType<ExportScope.RequestScope>(ExportScope.Requests(criteria));
        Assert.Equal((Id, SourceScope.Of([2]), ExportOrder.TimeThenSource), (requests.Session, requests.Sources, requests.Order));
        Assert.Equal(criteria, requests.Criteria);

        var plain = Assert.IsType<ExportScope.RequestScope>(ExportScope.Requests(Id, SourceScope.None));
        Assert.Equal(new(new(new(Id, SourceScope.None, UriFilter.Any), null), StatusFilter.Any), plain.Criteria);

        Assert.Equal((Id, SourceScope.All, ExportOrder.SourceThenLine), (Issues.Session, Issues.Sources, Issues.Order));
        Assert.NotEqual(ExportScope.Issues(Id, SourceScope.All), ExportScope.Issues(Id, SourceScope.None));
    }

    [Fact]
    public void A1_invalid_requests_are_rejected_with_a_reason()
    {
        Assert.Equal(ExportRequestError.SessionMissing, Reject(ExportScope.Requests(default, SourceScope.All), ExportFormat.Csv, ExportField.Status));
        Assert.Equal(ExportRequestError.UnknownFormat, Reject(Requests, (ExportFormat)3, ExportField.Status));
        Assert.Equal(ExportRequestError.NoFields, Reject(Requests, ExportFormat.Json));
        Assert.Equal(ExportRequestError.DuplicateField, Reject(Requests, ExportFormat.Xlsx, ExportField.Status, ExportField.Status));
        Assert.Equal(ExportRequestError.FieldNotAvailable, Reject(Requests, ExportFormat.Csv, ExportField.IssueKind));
        Assert.Equal(ExportRequestError.FieldNotAvailable, Reject(Issues, ExportFormat.Csv, ExportField.Status));
        Assert.Equal(ExportRequestError.FieldNotAvailable, Reject(Requests, ExportFormat.Csv, (ExportField)999));
    }

    [Fact]
    public void A1_requests_are_snapshots_in_the_fixed_column_order()
    {
        ExportField[] fields = [ExportField.Status, ExportField.LineNumber];
        var request = Create(Requests, fields);
        fields[0] = ExportField.PeerIp;

        Assert.Equal(["line_number", "status"], request.Columns.Select(c => c.Name));
        Assert.Throws<NotSupportedException>(() => ((IList)request.Columns).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList)ExportColumn.ForRequests).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList)ExportColumn.ForIssues).Clear());
    }

    [Fact]
    public void A2_columns_are_a_fixed_list_and_sensitive_ones_start_unselected()
    {
        Assert.Equal(
            [
                "source_id", "environment", "host", "site", "file_name", "line_number", "time_utc", "method", "uri_stem",
                "status", "sub_status", "win32_status", "time_taken_ms", "bytes_sent", "bytes_received",
            ],
            Requests.AvailableColumns.Where(c => c.IsDefault).Select(c => c.Name));
        Assert.Equal(
            [
                "peer_ip", "source_ip", "origin_evidence", "origin_unknown_reason", "device_state", "browser",
                "operating_system", "device_kind", "referer_state", "referer_site",
            ],
            Requests.AvailableColumns.Where(c => !c.IsDefault).Select(c => c.Name));
        Assert.Equal(
            ["source_id", "environment", "host", "site", "file_name", "line_number", "issue_kind", "issue_field"],
            Issues.AvailableColumns.Where(c => c.IsDefault).Select(c => c.Name));

        string Names(ExportSensitivity kind) => string.Join(",", Requests.AvailableColumns.Where(c => c.Sensitivity == kind).Select(c => c.Name));
        Assert.Equal(
            ("file_name", "uri_stem", "peer_ip,source_ip"),
            (Names(ExportSensitivity.FileName), Names(ExportSensitivity.Uri), Names(ExportSensitivity.IpAddress)));
    }

    private static readonly SessionSummary Session = new(Id, [new(1, "A.log", new("正式", "WEB01", null, HostEvidence.Manual), 1, 1)]);

    private static ExportRow ProjectAll(RequestDetail row) =>
        new ExportProjection(Create(Requests, [.. Requests.AvailableColumns.Select(c => c.Field)]), Session).Project(row);

    private static string? Show(ExportValue value) =>
        value.IsMissing ? null : value.Text ?? (value.Integer ?? value.UtcTicks)!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void A2_projection_never_reads_raw_fields_or_the_unverified_client_ip()
    {
        var time = new DateTimeOffset(2026, 8, 1, 18, 0, 0, TimeSpan.FromHours(8)).AddTicks(1);
        var row = new RequestDetail(
            new(new(Id, 1, 3), time, "GET", "/pay", 503, long.MaxValue), 4, 0, Secret, 0, null,
            [new("cookie", Secret), new("cs-uri-query", Secret)])
        {
            Context = new(ClientOrigin.Forwarded(IPAddress.Parse("10.0.0.2"), IPAddress.Parse("192.0.2.10")))
            {
                Device = DeviceInfo.Known("Firefox", null, DeviceKind.Phone),
                Referer = RefererInfo.Known("https://example.test"),
            },
        };

        var values = ProjectAll(row).Values;

        Assert.Equal(
            [
                "1", "正式", "WEB01", null, "A.log", "3", $"{time.UtcTicks}", "GET", "/pay", "503", "4", "0", "9223372036854775807", "0", null,
                "10.0.0.2", "192.0.2.10", "forwarded_chain", null, "known", "Firefox", null, "phone", "known", "https://example.test",
            ],
            values.Select(Show));
        Assert.Throws<NotSupportedException>(() => ((IList)values).Clear());
        foreach (var (column, value) in Requests.AvailableColumns.Zip(values))
        {
            Assert.True(value.IsMissing || value.Type == column.Type, column.Name);
        }
    }

    [Fact]
    public void A2_missing_values_stay_apart_from_zero_and_empty_text()
    {
        var values = ProjectAll(new(new(new(Id, 1, 1), null, null, "", null, 0), null, null, null, null, null, [])).Values;

        Assert.Equal(
            [
                "1", "正式", "WEB01", null, "A.log", "1", null, null, "", null, null, null, "0", null, null,
                null, null, "unknown", "peer_missing", "not_derived", null, null, null, "not_derived", null,
            ],
            values.Select(Show));
        Assert.True(default(ExportValue).IsMissing);
        Assert.NotEqual(default, ExportValue.Of(0L));
    }

    [Fact]
    public void A2_every_code_is_distinct()
    {
        var peer = IPAddress.Loopback;
        var reasons = Enum.GetValues<OriginUnknownReason>().Select(r => ProjectAll(new(new(new(Id, 1, 1), null, null, null, null, null), null, null, null, null, null, [])
        {
            Context = new(ClientOrigin.Unknown(r is OriginUnknownReason.PeerMissing or OriginUnknownReason.PeerInvalid ? null : peer, r)),
        }).Values[18].Text).ToList();
        Assert.Equal(reasons.Count, reasons.OfType<string>().Distinct().Count());

        var projection = new ExportProjection(Create(Issues, ExportField.IssueKind), Session);
        var kinds = Enum.GetValues<IssueKind>().Select(k => projection.Project(new IssueSummary(new(Id, 1, 1), k, null)).Values[0].Text).ToList();
        Assert.Equal(kinds.Count, kinds.OfType<string>().Distinct().Count());
    }

    [Fact]
    public void A2_issue_fields_only_show_known_names()
    {
        var projection = new ExportProjection(Create(Issues, ExportField.IssueField, ExportField.IssueKind), Session);

        IEnumerable<string?> Project(string? name) => projection.Project(new IssueSummary(new(Id, 1, 6), IssueKind.InvalidNumber, name)).Values.Select(Show);
        Assert.Equal(["invalid_number", "time-taken"], Project("time-taken"));
        Assert.Equal(["invalid_number", null], Project(Secret));
        Assert.Equal(["invalid_number", null], Project(null));
    }

    [Fact]
    public void A2_projection_rejects_rows_outside_the_request()
    {
        var request = Create(Issues, ExportField.IssueKind);
        var projection = new ExportProjection(request, Session);

        Assert.Throws<ArgumentException>(() => new ExportProjection(request, Session with { Id = new(Guid.NewGuid()) }));
        Assert.Throws<ArgumentException>(() => projection.Project(new IssueSummary(new(new(Guid.NewGuid()), 1, 1), default, null)));
        Assert.Throws<ArgumentException>(() => projection.Project(new IssueSummary(new(Id, 2, 1), default, null)));
        Assert.Throws<InvalidOperationException>(
            () => projection.Project(new RequestDetail(new(new(Id, 1, 1), null, null, null, null, null), null, null, null, null, null, [])));
    }

    [Fact]
    public void A4_destination_protects_inputs_and_session_files()
    {
        var root = Path.Combine(Path.GetTempPath(), "clio-export");
        var log = Path.Combine(root, "logs", "A.log");
        List<string> locked = [log, Path.Combine(root, "sessions") + Path.DirectorySeparatorChar];

        ExportDestinationError? Check(string path) =>
            ExportDestination.TryCreate(path, true, locked, out var found, out var error) == (found is not null) ? error : throw new InvalidOperationException();

        Assert.Equal(ExportDestinationError.InvalidPath, Check(""));
        Assert.Equal(ExportDestinationError.InvalidPath, Check("out.csv"));
        Assert.Equal(ExportDestinationError.InvalidPath, Check(root + Path.DirectorySeparatorChar));
        Assert.Equal(ExportDestinationError.Protected, Check(log));
        Assert.Equal(ExportDestinationError.Protected, Check(Path.Combine(root, "LOGS", "x", "..", "a.LOG")));
        Assert.Equal(ExportDestinationError.Protected, Check(Path.Combine(root, "sessions", "1", "session.duckdb")));
        Assert.Null(Check(Path.Combine(root, "logs", "A.log.csv")));
        Assert.Null(Check(Path.Combine(root, "sessions2", "out.csv")));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(ExportDestinationError.InvalidPath, Check(log + ":hidden"));
        }

        Assert.True(ExportDestination.TryCreate(Path.Combine(root, "out.csv"), false, locked, out var destination, out _));
        locked.Clear();
        Assert.False(destination.CanOverwrite);
        Assert.Equal(2, destination.ProtectedPaths.Count);
        Assert.Throws<NotSupportedException>(() => ((IList)destination.ProtectedPaths).Clear());
    }
}
