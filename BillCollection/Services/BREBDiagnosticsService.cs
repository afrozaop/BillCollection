using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BillCollection.Interfaces;
using BillCollection.Models.BREB;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    /// <summary>
    /// Read-only conformance check of the ICBS API: does BREB answer the way specification v1.5 says?
    /// It logs in, asks about a bill and the reports, and compares the answers with the specification.
    /// It never submits, acknowledges or disputes a payment (do those by hand, see the checklist on the screen).
    /// </summary>
    public class BREBDiagnosticsService : IBREBDiagnosticsService
    {
        private static readonly HashSet<int> MfsPayerTypes = new() { 1, 3, 11, 12 };
        private static readonly HashSet<int> AgentPayerTypes = new() { 1, 2, 8, 10, 11 };

        private readonly IBREBApiClient _api;
        private readonly IBREBTokenProvider _tokens;
        private readonly IHttpClientFactory _factory;
        private readonly BREBOptions _options;
        private readonly ILogger<BREBDiagnosticsService> _logger;

        public BREBDiagnosticsService(
            IBREBApiClient api,
            IBREBTokenProvider tokens,
            IHttpClientFactory factory,
            IOptions<BREBOptions> options,
            ILogger<BREBDiagnosticsService> logger)
        {
            _api = api;
            _tokens = tokens;
            _factory = factory;
            _options = options.Value;
            _logger = logger;
        }

        private sealed record Outcome(BREBCheckVerdict Verdict, string Actual, string? Note = null);

        private static string Describe<T>(BREBApiResponse<T> r) =>
            r.Errors.Count == 0 ? $"Status {r.Status}" : $"Status {r.Status} - {r.ErrorText}";

        public async Task<BREBDiagnosticsReport> RunAsync(
            BREBDiagnosticsInput input, CancellationToken ct = default)
        {
            var report = new BREBDiagnosticsReport
            {
                RanOn = DateTime.Now,
                BaseUrl = _options.BaseUrl,
                UseMock = _options.UseMock,
                PayerTypeId = _options.PayerTypeId
            };

            if (_options.UseMock)
            {
                report.Checks.Add(new BREBCheckResult
                {
                    Name = "All checks",
                    Expected = "BREB:UseMock = false",
                    Actual = "Test mode: the BREB API is not connected.",
                    Verdict = BREBCheckVerdict.Skipped
                });
                return report;
            }

            var payer = string.IsNullOrWhiteSpace(input.PayerId) ? "connection-check" : input.PayerId.Trim();
            var routing = string.IsNullOrWhiteSpace(input.BranchRoutingNo) ? null : input.BranchRoutingNo.Trim();
            var sms = string.IsNullOrWhiteSpace(input.TestSmsAccountNo) ? null : input.TestSmsAccountNo.Trim();
            var needsRouting = !MfsPayerTypes.Contains(_options.PayerTypeId);
            var agent = AgentPayerTypes.Contains(_options.PayerTypeId) ? _options.AgentId : null;
            var routingMissing = needsRouting && routing == null;

            BREBBillingInfoRequest Bill(string account, int type = 50) => new()
            {
                SMSAccountNo = account,
                BillType = type,
                PayerId = payer,
                PayerTypeId = _options.PayerTypeId,
                BranchRoutingNo = routing,
                AgentId = agent
            };

            async Task Run(string name, string expected, Func<Task<Outcome>> body)
            {
                var watch = Stopwatch.StartNew();
                BREBCheckResult result;
                try
                {
                    var o = await body();
                    result = new BREBCheckResult { Name = name, Expected = expected, Verdict = o.Verdict, Actual = o.Actual, Note = o.Note };
                }
                catch (BREBApiException ex)
                {
                    result = new BREBCheckResult { Name = name, Expected = expected, Verdict = BREBCheckVerdict.Fail, Actual = ex.Message };
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "BREB connection check '{Check}' crashed.", name);
                    result = new BREBCheckResult { Name = name, Expected = expected, Verdict = BREBCheckVerdict.Fail, Actual = "Unexpected error: " + ex.Message };
                }

                result.Milliseconds = watch.ElapsedMilliseconds;
                report.Checks.Add(result);
            }

            void Skip(string name, string expected, string reason) =>
                report.Checks.Add(new BREBCheckResult { Name = name, Expected = expected, Verdict = BREBCheckVerdict.Skipped, Actual = reason });

            // ------------------------------------------------------------- 1. login
            await Run("1. Login (username + password)",
                "Status 200 with AccessToken, ExpiresIn, RefreshToken, RefreshTokenExpiresAt, AuthenticationLimit",
                async () =>
                {
                    _tokens.InvalidateAll();
                    await _tokens.GetAccessTokenAsync(ct);
                    var li = _tokens.LastLoginInfo;
                    if (li == null) return new Outcome(BREBCheckVerdict.Fail, "Logged in, but no login details were recorded.");

                    var text = $"OK. Token valid {li.ExpiresInMinutes} min; " +
                               (li.HasRefreshToken ? $"refresh token valid about {li.RefreshLifetimeMinutes:0} min" : "NO refresh token returned") +
                               $"; AuthenticationLimit: {li.AuthenticationLimit ?? "not returned"}";

                    return li.ExpiresInMinutes > 0 && li.HasRefreshToken
                        ? new Outcome(BREBCheckVerdict.Pass, text)
                        : new Outcome(BREBCheckVerdict.Info, text, "Without a refresh token every renewal is a full login and uses up the daily limit.");
                });

            // ------------------------------------------------------------- 2. refresh token
            await Run("2. Renew with the refresh token",
                "A new AccessToken without a new full login (the daily AuthenticationLimit is not used up)",
                async () =>
                {
                    var li = _tokens.LastLoginInfo;
                    if (li == null || !li.HasRefreshToken)
                        return new Outcome(BREBCheckVerdict.Skipped, "Check 1 did not return a usable refresh token.");

                    _tokens.InvalidateAccessToken();
                    await _tokens.GetAccessTokenAsync(ct);

                    return _tokens.LastLoginInfo?.Method == "refresh token"
                        ? new Outcome(BREBCheckVerdict.Pass, "The refresh token was accepted.")
                        : new Outcome(BREBCheckVerdict.Info, "BREB did not accept the refresh token; a full login was used instead.",
                            "Each full login counts against the daily limit. Ask BREB how long refresh tokens really live.");
                });

            // ------------------------------------------------------------- 3. unknown account
            if (routingMissing)
            {
                Skip("3. Bill query - unknown account", "Status 404, code 404.1 'Billing information not found.'", "Enter a branch routing number above (bank payer types need one).");
                Skip("4. Bill query - missing SMS account", "Status 400, code 400.1 'SMS Account No. is required.'", "Enter a branch routing number above.");
            }
            else
            {
                await Run("3. Bill query - unknown account",
                    "Status 404, code 404.1 'Billing information not found.'",
                    async () =>
                    {
                        var r = await _api.BillingInfoAsync(Bill("0000000000000"), ct);
                        return r.Status == 404 && r.HasError("404.1")
                            ? new Outcome(BREBCheckVerdict.Pass, Describe(r))
                            : new Outcome(BREBCheckVerdict.Info, Describe(r), "BREB answered differently from the specification.");
                    });

                await Run("4. Bill query - SMS account missing",
                    "Status 400, code 400.1 'SMS Account No. is required.'",
                    async () =>
                    {
                        var r = await _api.BillingInfoAsync(Bill(string.Empty), ct);
                        return r.Status == 400 && r.HasError("400.1")
                            ? new Outcome(BREBCheckVerdict.Pass, Describe(r))
                            : new Outcome(BREBCheckVerdict.Info, Describe(r), "BREB answered differently from the specification.");
                    });
            }

            // ------------------------------------------------------------- 5. invalid token (raw call)
            await Run("5. Call with an invalid token",
                "Status 401 (code 401 'Unauthorized' or 401.1 'Invalid Token.')",
                async () =>
                {
                    using var client = _factory.CreateClient("BREB");
                    using var request = new HttpRequestMessage(HttpMethod.Post, "billinginfo")
                    {
                        Content = JsonContent.Create(Bill("0000000000000"), options: BREBJson.Options)
                    };
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "invalid-token-for-connection-check");

                    using var response = await client.SendAsync(request, ct);
                    var body = await response.Content.ReadAsStringAsync(ct);

                    BREBApiResponse<JsonElement>? parsed = null;
                    try { parsed = JsonSerializer.Deserialize<BREBApiResponse<JsonElement>>(body, BREBJson.Options); }
                    catch (JsonException) { }

                    var http = (int)response.StatusCode;
                    if (parsed == null)
                        return new Outcome(BREBCheckVerdict.Info, $"HTTP {http}, body is not the usual JSON.");

                    var actual = $"HTTP {http}; body {Describe(parsed)}";
                    var note = http == parsed.Status
                        ? "The HTTP status code equals the Status in the body."
                        : $"The HTTP status code ({http}) differs from the Status in the body ({parsed.Status}); the application reads the body, so this is fine.";

                    return parsed.Status == 401
                        ? new Outcome(BREBCheckVerdict.Pass, actual, note)
                        : new Outcome(BREBCheckVerdict.Info, actual, note);
                });

            // ------------------------------------------------------------- 6/7/8 a real test bill
            string? refNo = null;

            if (sms == null || routingMissing)
            {
                var reason = sms == null
                    ? "Enter a TEST SMS account number of BREB's test environment above."
                    : "Enter a branch routing number above.";
                Skip("6. Bill query - valid account", "Status 200 with RefNo, Amount, Vat, DueType, BillMonth, ExpiresIn, PaymentTimestamp", reason);
                Skip("7. Same payer asks again", "(not defined by the specification)", reason);
                Skip("8. Payment status of that bill", "Status \"10\" (Pending)", reason);
            }
            else
            {
                await Run("6. Bill query - valid account",
                    "Status 200 with RefNo, Amount, Vat, DueType, BillMonth, ExpiresIn, PaymentTimestamp",
                    async () =>
                    {
                        var r = await _api.BillingInfoAsync(Bill(sms), ct);
                        if (!r.IsSuccess || r.Data == null)
                            return new Outcome(BREBCheckVerdict.Info, Describe(r),
                                "This account cannot be paid right now (see the message). Try another test account.");

                        var b = r.Data;
                        refNo = b.RefNo;

                        var problems = new List<string>();
                        if (string.IsNullOrWhiteSpace(b.RefNo)) problems.Add("RefNo is missing");
                        if (b.Amount <= 0) problems.Add("Amount is not positive");
                        if (!int.TryParse(b.ExpiresIn, out var minutes) || minutes <= 0) problems.Add($"ExpiresIn '{b.ExpiresIn}' is not a positive number");
                        if (!DateTime.TryParse(b.PaymentTimestamp, out _)) problems.Add($"PaymentTimestamp '{b.PaymentTimestamp}' cannot be read");
                        if (b.DueType != "Normal" && b.DueType != "LPC") problems.Add($"DueType '{b.DueType}' is neither Normal nor LPC");
                        if (!DateTime.TryParseExact(b.BillMonth, "MMM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                            problems.Add($"BillMonth '{b.BillMonth}' is not like Jan-2021");

                        var actual = $"Amount {b.Amount:0.00}, VAT {b.Vat:0.00}, {b.DueType}, {b.BillMonth}, lock {b.ExpiresIn} min, " +
                                     $"RefNo {b.RefNo?.Length ?? 0} characters (GUID: {(Guid.TryParse(b.RefNo, out _) ? "yes" : "no")})";

                        return problems.Count == 0
                            ? new Outcome(BREBCheckVerdict.Pass, actual, "The bill is now locked for " + b.ExpiresIn + " minutes.")
                            : new Outcome(BREBCheckVerdict.Fail, actual + " - " + string.Join("; ", problems));
                    });

                await Run("7. Same payer asks again",
                    "(not defined by the specification)",
                    async () =>
                    {
                        var r = await _api.BillingInfoAsync(Bill(sms), ct);
                        if (r.IsSuccess && r.Data != null)
                            return new Outcome(BREBCheckVerdict.Info,
                                r.Data.RefNo == refNo ? "Same RefNo again, the lock was renewed." : "A NEW RefNo was issued.",
                                "Good to know: the application asks BREB once per payment and keeps the bill for the Pay click.");

                        return new Outcome(BREBCheckVerdict.Info, Describe(r),
                            "BREB refuses a second query while the first one is locked. The application does not ask twice for one payment, so this is fine.");
                    });

                if (string.IsNullOrWhiteSpace(refNo))
                {
                    Skip("8. Payment status of that bill", "Status \"10\" (Pending)", "No RefNo from check 6.");
                }
                else
                {
                    await Run("8. Payment status of that bill",
                        "Status \"10\" (Pending): queried, not submitted",
                        async () =>
                        {
                            var r = await _api.PaymentStatusAsync(new BREBPaymentStatusRequest { SMSAccountNo = sms, RefNo = refNo! }, ct);
                            if (!r.IsSuccess || r.Data == null)
                                return new Outcome(BREBCheckVerdict.Info, Describe(r));

                            var code = r.Data.Status?.Trim();
                            return code == "10"
                                ? new Outcome(BREBCheckVerdict.Pass, "Status \"10\" (Pending)")
                                : new Outcome(BREBCheckVerdict.Info, $"Status \"{code}\"",
                                    "8 Reset, 9 Dispute, 10 Pending, 30 Waiting for Acknowledge, 50 Paid Acknowledged.");
                        });
                }
            }

            // ------------------------------------------------------------- 9. unknown RefNo
            await Run("9. Payment status - unknown RefNo",
                "Status 404, code 404.1 ('Data not found.' or 'Ref. No. expired.')",
                async () =>
                {
                    var r = await _api.PaymentStatusAsync(new BREBPaymentStatusRequest
                    {
                        SMSAccountNo = sms ?? "0000000000000",
                        RefNo = "connection-check-unknown-ref"
                    }, ct);

                    return r.Status == 404 && r.HasError("404.1")
                        ? new Outcome(BREBCheckVerdict.Pass, Describe(r))
                        : new Outcome(BREBCheckVerdict.Info, Describe(r), "BREB answered differently from the specification.");
                });

            // ------------------------------------------------------------- 10-12 reports
            var today = DateTime.Today.ToString("yyyy-MM-dd");

            async Task<Outcome> DetailOutcome(int status)
            {
                var r = await _api.ReportDetailAsync(new BREBReportDetailRequest
                {
                    CollectionDate = today,
                    CollectionStatus = status,
                    BranchRoutingNo = routing,
                    AgentId = agent
                }, ct);

                if (r.IsSuccess && r.Data != null)
                    return new Outcome(BREBCheckVerdict.Pass, $"Status 200, {r.Data.TotalCount} entr{(r.Data.TotalCount == 1 ? "y" : "ies")} for today");

                return r.Status == 404 && r.HasError("404.1")
                    ? new Outcome(BREBCheckVerdict.Pass, Describe(r), "Nothing collected today: BREB answers 404.1, as the specification says.")
                    : new Outcome(BREBCheckVerdict.Info, Describe(r));
            }

            await Run("10. Report: paid today (status 50)", "Status 200 with TotalCount and Entities, or 404.1 'Information not found.'", () => DetailOutcome(50));
            await Run("11. Report: waiting today (status 30)", "Status 200 with TotalCount and Entities, or 404.1 'Information not found.'", () => DetailOutcome(30));

            await Run("12. Report: summary of the last 7 days",
                "Status 200 with TotalCount and Entities (PaymentDate, NoOfBill, Amount, Vat), or 404.1",
                async () =>
                {
                    var r = await _api.ReportSummaryAsync(new BREBReportSummaryRequest
                    {
                        StartDate = DateTime.Today.AddDays(-6).ToString("yyyy-MM-dd"),
                        EndDate = today,
                        BranchRoutingNo = routing,
                        AgentId = agent
                    }, ct);

                    if (r.IsSuccess && r.Data != null)
                    {
                        var dateOk = r.Data.Entities.All(e => DateTime.TryParse(e.PaymentDate, out _));
                        return dateOk
                            ? new Outcome(BREBCheckVerdict.Pass, $"Status 200, {r.Data.TotalCount} day(s), {r.Data.Entities.Sum(e => e.NoOfBill)} bill(s)")
                            : new Outcome(BREBCheckVerdict.Fail, "A PaymentDate could not be read.");
                    }

                    return r.Status == 404 && r.HasError("404.1")
                        ? new Outcome(BREBCheckVerdict.Pass, Describe(r), "Nothing collected in the period: 404.1, as the specification says.")
                        : new Outcome(BREBCheckVerdict.Info, Describe(r));
                });

            return report;
        }

        public string ToText(BREBDiagnosticsReport report)
        {
            var sb = new StringBuilder();
            sb.AppendLine("BREB / ICBS connection check");
            sb.AppendLine($"Run on     : {report.RanOn:dd-MMM-yyyy HH:mm:ss}");
            sb.AppendLine($"API address: {report.BaseUrl}");
            sb.AppendLine($"Payer type : {report.PayerTypeId}");
            sb.AppendLine($"Result     : {report.Passed} passed, {report.Failed} failed, {report.Infos} info, {report.Skipped} skipped");
            sb.AppendLine(new string('-', 78));

            foreach (var c in report.Checks)
            {
                sb.AppendLine($"[{c.Verdict.ToString().ToUpperInvariant()}] {c.Name}  ({c.Milliseconds} ms)");
                sb.AppendLine($"    Specification: {c.Expected}");
                sb.AppendLine($"    BREB answered: {c.Actual}");
                if (!string.IsNullOrWhiteSpace(c.Note)) sb.AppendLine($"    Note         : {c.Note}");
            }

            sb.AppendLine(new string('-', 78));
            sb.AppendLine("This report contains no password and no token.");
            return sb.ToString();
        }
    }
}
