using BillCollection.Models.BGDCL;
using BillCollection.Interfaces;
using BillCollection.Models.BREB;
using BillCollection.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.DataProtection;

var url = args.Length > 0 ? args[0] : "http://localhost:5099";
var admin = new HttpClient { BaseAddress = new Uri(url) };
async Task<string> State() => await admin.GetStringAsync("/_mock/state");
async Task<string> Admin(string path) => await (await admin.PostAsync(path, null)).Content.ReadAsStringAsync();

var capturedLogs = new List<string>();
int pass = 0, fail = 0;
void Check(string name, bool ok, string? detail = null)
{
    if (ok) pass++; else fail++;
    Console.WriteLine($"  [{(ok ? "PASS" : "FAIL")}] {name}" + (ok || detail == null ? "" : $"   <-- {detail}"));
}

ServiceProvider Build(BREBOptions o, int timeoutSec = 3, string? credDir = null)
{
    credDir ??= Path.Combine(Path.GetTempPath(), "harness-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(credDir);
    o.CredentialStorePath ??= Path.Combine(credDir, "c.json");

    var sc = new ServiceCollection();
    sc.AddLogging(b => b.SetMinimumLevel(LogLevel.Information).AddProvider(new CaptureProvider(capturedLogs)));
    sc.AddSingleton<IOptions<BREBOptions>>(Options.Create(o));
    sc.AddSingleton<IHostEnvironment>(new FakeEnv { ContentRootPath = credDir });
    sc.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(credDir, "keys")));
    sc.AddHttpClient("BREB", c =>
    {
        c.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/");
        c.Timeout = TimeSpan.FromSeconds(timeoutSec);
    });
    sc.AddSingleton<IBREBCredentialStore, BREBCredentialStore>();
    sc.AddSingleton<IBREBTokenProvider, BREBTokenProvider>();
    sc.AddScoped<IBREBApiClient, BREBApiClient>();
    sc.AddScoped<IBREBPasswordService, BREBPasswordService>();
    sc.AddScoped<IBREBDiagnosticsService, BREBDiagnosticsService>();
    return sc.BuildServiceProvider();
}

var good = new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "mock-pass-123", TokenSafetyMarginSeconds = 60 };
var sp = Build(good);
IBREBApiClient Api() => sp.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>();
string TodayStr() => DateTime.Now.ToString("yyyy-MM-dd");

BREBBillingInfoRequest Bill(string sms, string payer = "bkbvas1604", int type = 50, string? routing = "090123456") =>
    new() { SMSAccountNo = sms, BillType = type, PayerId = payer, PayerTypeId = 6, BranchRoutingNo = routing };

int seq = 0;
string Ptid() => DateTime.Now.ToString("ddMMyyHHmmssfff") + (seq++ % 10);   // like production + counter, to stay unique in a fast loop

await Admin("/_mock/reset");

// ------------------------------------------------------------------ 1. authentication
Console.WriteLine("\n1. Authentication / token handling");
var r1 = await Api().BillingInfoAsync(Bill("1010032036503"));
Check("first call authenticates and bill query works", r1.IsSuccess, r1.ErrorText);
Check("second call re-uses the cached token (login count stays 1)",
    (await Api().BillingInfoAsync(Bill("1010032036507"))).IsSuccess &&
    (await State()).Contains("\"authCount\":1"));

await Admin("/_mock/revoke-access-tokens");
var rr = await Api().BillingInfoAsync(Bill("1010032036503"));
var st = await State();
Check("revoked token -> 401 -> client renews with refresh token and retries", rr.IsSuccess, rr.ErrorText);
Check("... and the refresh did NOT use another full login", st.Contains("\"authCount\":1"), st);

var badUser = Build(new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "wrong" });
try { await badUser.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>().BillingInfoAsync(Bill("1010032036503")); Check("wrong password -> exception", false); }
catch (BREBApiException ex) { Check("wrong password -> BREBApiException with BREB message", ex.Message.Contains("Username or password is invalid"), ex.Message); }

var badKey = Build(new BREBOptions { BaseUrl = url, ApiKey = "nope", Username = "bkb_mock", Password = "mock-pass-123" });
try { await badKey.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>().BillingInfoAsync(Bill("1010032036503")); Check("wrong API key -> exception", false); }
catch (BREBApiException ex) { Check("wrong API key -> BREBApiException with BREB message", ex.Message.Contains("API Key is invalid"), ex.Message); }

var down = Build(new BREBOptions { BaseUrl = "http://localhost:59999", ApiKey = "x", Username = "x", Password = "x" });
try { await down.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>().BillingInfoAsync(Bill("1010032036503")); Check("server down -> exception", false); }
catch (BREBApiException ex) { Check("server down -> friendly BREBApiException (VPN message)", ex.Message.Contains("unreachable"), ex.Message); }

// ------------------------------------------------------------------ 2. billinginfo
Console.WriteLine("\n2. /billinginfo");
await Admin("/_mock/reset");
var b = await Api().BillingInfoAsync(Bill("1010032036503"));
Check("200: fields parsed (Amount 328, Vat 16, DueType Normal)", b.IsSuccess && b.Data!.Amount == 328 && b.Data.Vat == 16 && b.Data.DueType == "Normal", b.ErrorText);
Check("ExpiresIn came as a JSON number and is read as \"5\"", b.Data?.ExpiresIn == "5", b.Data?.ExpiresIn);
Check("RefNo is an opaque 50-char string (not a GUID)", b.Data?.RefNo?.Length == 50 && !Guid.TryParse(b.Data.RefNo, out _), b.Data?.RefNo);

var miss = await Api().BillingInfoAsync(new BREBBillingInfoRequest { SMSAccountNo = "", BillType = 50, PayerId = "", PayerTypeId = 2 });
Check("400: all missing fields reported together (SMS, PayerId, Routing, AgentID)",
    miss.Status == 400 && miss.Errors.Count == 4 && miss.HasError("400.1"), miss.ErrorText);
var nf = await Api().BillingInfoAsync(Bill("9999999999999"));
Check("404.1 account not found", nf.Status == 404 && nf.HasError("404.1"), nf.ErrorText);
var paid = await Api().BillingInfoAsync(Bill("1010032036505"));
Check("202.1 bill already paid", paid.Status == 202 && paid.HasError("202.1"), paid.ErrorText);
var lpc = await Api().BillingInfoAsync(Bill("1010032036506"));
Check("202.4 LPC date over", lpc.Status == 202 && lpc.HasError("202.4"), lpc.ErrorText);
var other = await Api().BillingInfoAsync(Bill("1010032036503", payer: "someone_else"));
Check("202.3 bill locked by another payer", other.Status == 202 && other.HasError("202.3"), other.ErrorText);
var bt = await Api().BillingInfoAsync(Bill("1010032036503", type: 99));
Check("401.2 no permission for bill type", bt.Status == 401 && bt.HasError("401.2"), bt.ErrorText);
var another = await Api().BillingInfoAsync(Bill("2020000000001", type: 20));
Check("other bill type (20): amount only, no DueType/Vat", another.IsSuccess && another.Data!.Amount == 5000 && another.Data.DueType == null && another.Data.ExpiresIn == "14", another.ErrorText);

// ------------------------------------------------------------------ 3. submit + acknowledge
Console.WriteLine("\n3. /paymentsubmit and /paymentacknowledgment (happy path)");
await Admin("/_mock/reset");
var q = await Api().BillingInfoAsync(Bill("1010032036503"));
var refNo = q.Data!.RefNo!;
var wrongAmt = await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036503", RefNo = refNo, PayerTransactionId = Ptid(), Amount = 100 });
Check("400.2 amount mismatch, message carries the real amount", wrongAmt.Status == 400 && wrongAmt.HasError("400.2") && wrongAmt.ErrorText.Contains("328.00"), wrongAmt.ErrorText);
var noRef = await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036503", RefNo = "unknown-ref", PayerTransactionId = Ptid(), Amount = 328 });
Check("404.1 unknown RefNo", noRef.Status == 404 && noRef.HasError("404.1"), noRef.ErrorText);

var ptid = Ptid();
var sub = await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036503", RefNo = refNo, PayerTransactionId = ptid, Amount = 328 });
Check("submit 200 + 'Waiting for Acknowledgment' + ExpiresAt", sub.IsSuccess && sub.Data!.Message == "Waiting for Acknowledgment" && !string.IsNullOrEmpty(sub.Data.ExpiresAt), sub.ErrorText);
var subAgain = await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036503", RefNo = refNo, PayerTransactionId = Ptid(), Amount = 328 });
Check("submit twice -> 202.2 already submitted", subAgain.Status == 202 && subAgain.HasError("202.2"), subAgain.ErrorText);
var stWait = await Api().PaymentStatusAsync(new BREBPaymentStatusRequest { SMSAccountNo = "1010032036503", RefNo = refNo });
Check("paymentstatus = \"30\" (Waiting for Acknowledge)", stWait.IsSuccess && stWait.Data!.Status == "30", stWait.ErrorText);

var ack = await Api().PaymentAcknowledgeAsync(new BREBPaymentAcknowledgmentRequest { SMSAccountNo = "1010032036503", RefNo = refNo, PayerTransactionId = ptid });
Check("acknowledge 200 'Success'", ack.IsSuccess && ack.Data!.Message == "Success", ack.ErrorText);
var ack2 = await Api().PaymentAcknowledgeAsync(new BREBPaymentAcknowledgmentRequest { SMSAccountNo = "1010032036503", RefNo = refNo });
Check("acknowledge twice -> 202.1 already paid", ack2.Status == 202 && ack2.HasError("202.1"), ack2.ErrorText);
var stPaid = await Api().PaymentStatusAsync(new BREBPaymentStatusRequest { SMSAccountNo = "1010032036503", RefNo = refNo });
Check("paymentstatus = \"50\" (Paid Acknowledged)", stPaid.Data?.Status == "50", stPaid.ErrorText);
var after = await Api().BillingInfoAsync(Bill("1010032036503"));
Check("bill is now 202.1 already paid", after.Status == 202 && after.HasError("202.1"), after.ErrorText);

var q2 = await Api().BillingInfoAsync(Bill("1010032036507"));
var dup = await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036507", RefNo = q2.Data!.RefNo!, PayerTransactionId = ptid, Amount = 1500 });
Check("400.3 duplicate PayerTransactionId", dup.Status == 400 && dup.HasError("400.3"), dup.ErrorText);

// ------------------------------------------------------------------ 4. missed acknowledgement + dispute
Console.WriteLine("\n4. Missed acknowledgement window -> dispute -> BREB decision");
var q3 = await Api().BillingInfoAsync(Bill("1010032036507"));
var ref3 = q3.Data!.RefNo!; var ptid3 = Ptid();
await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036507", RefNo = ref3, PayerTransactionId = ptid3, Amount = 1500 });
var early = await Api().DisputeAsync(new BREBDisputeRequest { SMSAccountNo = "1010032036507", RefNo = ref3, PayerTransactionId = ptid3, DisputeType = 5 });
Check("dispute while acknowledgement is still possible -> 202.4 'in progress'", early.Status == 202 && early.HasError("202.4"), early.ErrorText);

await Admin("/_mock/expire-ack");
var late = await Api().PaymentAcknowledgeAsync(new BREBPaymentAcknowledgmentRequest { SMSAccountNo = "1010032036507", RefNo = ref3 });
Check("acknowledge after ExpiresAt -> 202.2 'Manual reconciliation required'", late.Status == 202 && late.HasError("202.2") && late.ErrorText.Contains("Manual reconciliation"), late.ErrorText);

var disp = await Api().DisputeAsync(new BREBDisputeRequest { SMSAccountNo = "1010032036507", RefNo = ref3, PayerTransactionId = ptid3, DisputeType = 5 });
Check("dispute (5 = Acknowledge) accepted: 'Received Successfully.'", disp.IsSuccess && disp.Data!.Message == "Received Successfully." && disp.Data.DisputeType == "5", disp.ErrorText);
var disp2 = await Api().DisputeAsync(new BREBDisputeRequest { SMSAccountNo = "1010032036507", RefNo = ref3, PayerTransactionId = ptid3, DisputeType = 5 });
Check("dispute twice -> 202.1 already submitted", disp2.Status == 202 && disp2.HasError("202.1"), disp2.ErrorText);
var st9 = await Api().PaymentStatusAsync(new BREBPaymentStatusRequest { SMSAccountNo = "1010032036507", RefNo = ref3 });
Check("paymentstatus = \"9\" (Submitted for Dispute)", st9.Data?.Status == "9", st9.ErrorText);

var rep30 = await Api().ReportDetailAsync(new BREBReportDetailRequest { CollectionDate = TodayStr(), CollectionStatus = 30, BranchRoutingNo = "090123456" });
Check("report/detail status 30 lists the disputed bill with its Message",
    rep30.IsSuccess && rep30.Data!.Entities.Any(e => e.RefNo == ref3 && e.Message == "Submitted for Dispute"), rep30.ErrorText);

await Admin("/_mock/resolve-disputes");
var st50 = await Api().PaymentStatusAsync(new BREBPaymentStatusRequest { SMSAccountNo = "1010032036507", RefNo = ref3 });
Check("after BREB resolves it -> status \"50\"", st50.Data?.Status == "50", st50.ErrorText);
var dispPaid = await Api().DisputeAsync(new BREBDisputeRequest { SMSAccountNo = "1010032036507", RefNo = ref3, PayerTransactionId = ptid3, DisputeType = 10 });
Check("dispute on an acknowledged payment -> 400.2 'Already Acknowledged.'", dispPaid.Status == 400 && dispPaid.ErrorText.Contains("Already Acknowledged"), dispPaid.ErrorText);

// ------------------------------------------------------------------ 5. reports
Console.WriteLine("\n5. /report/detail and /report/summary");
var det = await Api().ReportDetailAsync(new BREBReportDetailRequest { CollectionDate = TodayStr(), BranchRoutingNo = "090123456" });
Check("detail (default status 50): 2 paid bills, BillType read from number", det.IsSuccess && det.Data!.TotalCount == 2 && det.Data.Entities.All(e => e.BillType == "50"), det.ErrorText);
Check("detail: Amount/Vat parsed", det.Data!.Entities.Sum(e => e.Amount) == 1828 && det.Data.Entities.Sum(e => e.Vat) == 91, det.ErrorText);
var detWild = await Api().ReportDetailAsync(new BREBReportDetailRequest { CollectionDate = TodayStr(), BranchRoutingNo = "0901***" });
Check("detail: wildcard routing number '0901***' works", detWild.IsSuccess && detWild.Data!.TotalCount == 2, detWild.ErrorText);
var detNone = await Api().ReportDetailAsync(new BREBReportDetailRequest { CollectionDate = "2001-01-01" });
Check("detail: 404.1 'Information not found.'", detNone.Status == 404 && detNone.HasError("404.1"), detNone.ErrorText);
var detMissing = await Api().ReportDetailAsync(new BREBReportDetailRequest { CollectionDate = "" });
Check("detail: 400.1 date required", detMissing.Status == 400 && detMissing.HasError("400.1"), detMissing.ErrorText);
var sum = await Api().ReportSummaryAsync(new BREBReportSummaryRequest { StartDate = DateTime.Now.AddDays(-3).ToString("yyyy-MM-dd"), EndDate = TodayStr(), BranchRoutingNo = "090123456" });
Check("summary: 1 day, 2 bills, 1828.00, VAT 91",
    sum.IsSuccess && sum.Data!.TotalCount == 1 && sum.Data.Entities[0].NoOfBill == 2 && sum.Data.Entities[0].Amount == 1828 && sum.Data.Entities[0].Vat == 91, sum.ErrorText);
Check("summary: PaymentDate parses as a date", DateTime.TryParse(sum.Data?.Entities.FirstOrDefault()?.PaymentDate, out var pd) && pd.Date == DateTime.Today, sum.Data?.Entities.FirstOrDefault()?.PaymentDate);

// ------------------------------------------------------------------ 6. outcome-unknown handling
Console.WriteLine("\n6. Timeouts / server errors (the dangerous cases)");
await Admin("/_mock/reset");
var q6 = await Api().BillingInfoAsync(Bill("1010032036503"));
var ref6 = q6.Data!.RefNo!; var ptid6 = Ptid();

await Admin("/_mock/fault?endpoint=paymentsubmit&mode=timeout&when=after&delay=8");
try
{
    await Api().PaymentSubmitAsync(new BREBPaymentSubmitRequest { SMSAccountNo = "1010032036503", RefNo = ref6, PayerTransactionId = ptid6, Amount = 328 });
    Check("submit timeout -> exception", false);
}
catch (BREBApiException ex) { Check("submit timeout -> BREBApiException, OutcomeUnknown = true", ex.OutcomeUnknown, ex.Message); }

var truth = await Api().PaymentStatusAsync(new BREBPaymentStatusRequest { SMSAccountNo = "1010032036503", RefNo = ref6, PayerTransactionId = ptid6 });
Check("...BREB DID record it: paymentstatus = \"30\" (this is why 'Pending' + Check & Sync matters)", truth.Data?.Status == "30", truth.ErrorText);

await Admin("/_mock/fault?endpoint=paymentacknowledgment&mode=http500&when=after");
try { await Api().PaymentAcknowledgeAsync(new BREBPaymentAcknowledgmentRequest { SMSAccountNo = "1010032036503", RefNo = ref6 }); Check("acknowledge HTTP 500 -> exception", false); }
catch (BREBApiException ex) { Check("acknowledge answered 500 -> OutcomeUnknown = true, Status 500", ex.OutcomeUnknown && ex.Status == 500, ex.Message); }
var ackRetry = await Api().PaymentAcknowledgeAsync(new BREBPaymentAcknowledgmentRequest { SMSAccountNo = "1010032036503", RefNo = ref6 });
Check("...retry afterwards -> 202.1 already paid (acknowledge went through the first time)", ackRetry.Status == 202 && ackRetry.HasError("202.1"), ackRetry.ErrorText);

await Admin("/_mock/fault?endpoint=billinginfo&mode=http500&when=before");
var q500 = await Api().BillingInfoAsync(Bill("1010032036507"));
Check("billinginfo 500 (read-only call) -> returned as response, not thrown", q500.Status == 500, q500.ErrorText);

await Admin("/_mock/fault?endpoint=billinginfo&mode=garbage&when=before");
try { await Api().BillingInfoAsync(Bill("1010032036507")); Check("HTML error page -> exception", false); }
catch (BREBApiException ex) { Check("HTML / proxy error page -> BREBApiException 'Unexpected response'", ex.Message.Contains("Unexpected response"), ex.Message); }

await Admin("/_mock/config?alwaysHttp200=true");
var q200 = await Api().BillingInfoAsync(Bill("9999999999999"));
Check("server that answers HTTP 200 for everything: code still read from body", q200.Status == 404 && q200.HasError("404.1"), q200.ErrorText);
await Admin("/_mock/config?alwaysHttp200=false");

// ------------------------------------------------------------------ 7. changing the API password
Console.WriteLine("\n7. Changing the BREB API password (real client + password service + simulator)");
await Admin("/_mock/reset");
var cred7 = Path.Combine(Path.GetTempPath(), "pw7-" + Guid.NewGuid().ToString("N"));
var o7 = new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "mock-pass-123", UseMock = false };
var sp7 = Build(o7, 3, cred7);
IBREBPasswordService Pw() => sp7.CreateScope().ServiceProvider.GetRequiredService<IBREBPasswordService>();
IBREBApiClient Api7() => sp7.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>();
var store7 = sp7.GetRequiredService<IBREBCredentialStore>();
var tokens7 = sp7.GetRequiredService<IBREBTokenProvider>();
int ChangeCalls() { lock (capturedLogs) return capturedLogs.Count(l => l.Contains("BREB >> authenticate/changepassword")); }

var c1 = await Pw().ChangeAtBrebAsync("Brand-New-Pass-77", "admin");
Check("password changed at BREB and stored on the server", c1.Success && c1.BrebChanged && c1.SavedLocally && store7.GetPassword() == "Brand-New-Pass-77", c1.Message);
var afterChange = await Api7().BillingInfoAsync(Bill("1010032036503"));
Check("the next API call logs in again with the NEW password and works", afterChange.IsSuccess, afterChange.ErrorText);
Check("...which was a full login (login counter 2)", (await State()).Contains("\"authCount\":2"), await State());

var oldPw = Build(new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "mock-pass-123" }, 3);
try { await oldPw.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>().BillingInfoAsync(Bill("1010032036503")); Check("the OLD password no longer works", false); }
catch (BREBApiException ex) { Check("the OLD password is refused by BREB", ex.Message.Contains("Username or password is invalid"), ex.Message); }

var restart = Build(new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "mock-pass-123" }, 3, cred7);
var afterRestart = await restart.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>().BillingInfoAsync(Bill("1010032036503"));
Check("after an application restart the stored password is used (appsettings still holds the old one)", afterRestart.IsSuccess, afterRestart.ErrorText);

// valid token, but the stored "current" password is wrong -> BREB answers 401.1 "current password is not valid"; must NOT be sent twice
await Api7().BillingInfoAsync(Bill("1010032036507"));
store7.SavePassword("wrong-current-1", "x");
var before = ChangeCalls();
var cWrong = await Pw().ChangeAtBrebAsync("Whatever-Pass-88", "admin");
Check("wrong current password: BREB's reason is shown, nothing changes", !cWrong.Success && cWrong.Message.Contains("current password is not valid"), cWrong.Message);
Check("...and the request was sent only ONCE (a second wrong attempt could lock the account)", ChangeCalls() - before == 1, (ChangeCalls() - before).ToString());
store7.SavePassword("Brand-New-Pass-77", "x");
tokens7.InvalidateAll();

// no answer: BREB processed the change, we never heard
await Admin("/_mock/fault?endpoint=changepassword&mode=timeout&when=after&delay=8");
var cTimeout = await Pw().ChangeAtBrebAsync("Timeout-New-Pass-5", "admin");
Check("time-out: reported as 'MAY have been changed', stored password unchanged", !cTimeout.Success && cTimeout.Message.Contains("MAY have been changed") && store7.GetPassword() == "Brand-New-Pass-77", cTimeout.Message);
var testBad = await Pw().TestConnectionAsync();
Check("Test connection now fails: BREB really did change the password", !testBad.Success && testBad.Message.Contains("Username or password is invalid"), testBad.Message);
Check("Store password only (the new one) ...", Pw().StoreOnly("Timeout-New-Pass-5", "admin").Success);
var testOk = await Pw().TestConnectionAsync();
Check("... and Test connection succeeds again - recovery works", testOk.Success, testOk.Message);

await Admin("/_mock/reset");
var restoredPw = Build(new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "mock-pass-123" }, 3);
Check("/_mock/reset restores the original simulator password", (await restoredPw.CreateScope().ServiceProvider.GetRequiredService<IBREBApiClient>().BillingInfoAsync(Bill("1010032036503"))).IsSuccess);

string[] secrets = { "Brand-New-Pass-77", "Whatever-Pass-88", "wrong-current-1", "Timeout-New-Pass-5", "mock-pass-123" };
bool leaked; lock (capturedLogs) leaked = capturedLogs.Any(l => secrets.Any(s => l.Contains(s)));
Check("NO password appears in any log line (" + capturedLogs.Count + " lines checked)", !leaked, leaked ? capturedLogs.First(l => secrets.Any(s => l.Contains(s))) : null);
Check("the change request is logged with a hidden body", capturedLogs.Any(l => l.Contains("BREB >> authenticate/changepassword <hidden>")));
try { Directory.Delete(cred7, true); } catch { }

// ------------------------------------------------------------------ 8. connection check (read-only probe)
Console.WriteLine("\n8. Connection check (read-only probe against the simulator)");
await Admin("/_mock/reset");
var o8 = new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "mock-pass-123", UseMock = false, PayerTypeId = 6 };
var sp8 = Build(o8, 3);
IBREBDiagnosticsService Diag() => sp8.CreateScope().ServiceProvider.GetRequiredService<IBREBDiagnosticsService>();

var rep = await Diag().RunAsync(new BREBDiagnosticsInput { TestSmsAccountNo = "1010032036503", BranchRoutingNo = "090123456", PayerId = "admin" });
Check("12 checks ran", rep.Checks.Count == 12, rep.Checks.Count.ToString());
Check("none failed against the simulator (it follows the specification)", rep.Failed == 0, string.Join(" | ", rep.Checks.Where(c => c.Verdict == BREBCheckVerdict.Fail).Select(c => c.Name + ": " + c.Actual)));
Check("login, refresh-token renewal, 404.1, 400.1, 401 are all PASS", rep.Checks.Take(5).All(c => c.Verdict == BREBCheckVerdict.Pass), string.Join(",", rep.Checks.Take(5).Select(c => c.Verdict)));
Check("valid bill is checked field by field and PASSes", rep.Checks.Single(c => c.Name.StartsWith("6.")).Verdict == BREBCheckVerdict.Pass, rep.Checks.Single(c => c.Name.StartsWith("6.")).Actual);
Check("check 7 reports what the second query did (INFO)", rep.Checks.Single(c => c.Name.StartsWith("7.")).Verdict == BREBCheckVerdict.Info && rep.Checks.Single(c => c.Name.StartsWith("7.")).Actual.Contains("Same RefNo"));
Check("payment status of the queried bill is \"10\" (PASS)", rep.Checks.Single(c => c.Name.StartsWith("8.")).Verdict == BREBCheckVerdict.Pass);
Check("reports and unknown-RefNo checks PASS", rep.Checks.Where(c => c.Name.StartsWith("9.") || c.Name.StartsWith("10.") || c.Name.StartsWith("11.") || c.Name.StartsWith("12.")).All(c => c.Verdict == BREBCheckVerdict.Pass));
var tok8 = await sp8.GetRequiredService<IBREBTokenProvider>().GetAccessTokenAsync();
var text8 = Diag().ToText(rep);
Check("the text report contains neither the password nor a token", !text8.Contains("mock-pass-123") && !text8.Contains(tok8) && text8.Contains("[PASS]") && text8.Contains("no password and no token"));

var repNone = await Diag().RunAsync(new BREBDiagnosticsInput());
Check("without routing number / test account: bill checks are SKIPPED, nothing fails", repNone.Skipped == 5 && repNone.Failed == 0, $"skipped {repNone.Skipped}, failed {repNone.Failed}");

await Admin("/_mock/fault?endpoint=billinginfo&mode=garbage&when=before");
var repFault = await Diag().RunAsync(new BREBDiagnosticsInput { BranchRoutingNo = "090123456", PayerId = "admin" });
Check("an HTML error page in one check = that check FAILs, the others still run", repFault.Failed == 1 && repFault.Checks.Count == 12 && repFault.Checks.Single(c => c.Name.StartsWith("3.")).Verdict == BREBCheckVerdict.Fail, $"failed {repFault.Failed}");

var wrong = Build(new BREBOptions { BaseUrl = url, ApiKey = "MOCK-API-KEY", Username = "bkb_mock", Password = "wrong-password-1", UseMock = false, PayerTypeId = 6 }, 3);
var repWrong = await wrong.CreateScope().ServiceProvider.GetRequiredService<IBREBDiagnosticsService>().RunAsync(new BREBDiagnosticsInput { BranchRoutingNo = "090123456", PayerId = "admin" });
Check("wrong password: report is produced, login check FAILs with BREB's reason, no crash",
      repWrong.Checks.Count == 12 && repWrong.Checks[0].Verdict == BREBCheckVerdict.Fail && repWrong.Checks[0].Actual.Contains("Username or password is invalid"), repWrong.Checks[0].Actual);

var mockRep = await Build(new BREBOptions { BaseUrl = url, UseMock = true }, 3).CreateScope().ServiceProvider.GetRequiredService<IBREBDiagnosticsService>().RunAsync(new BREBDiagnosticsInput());
Check("test mode (UseMock): one SKIPPED line, nothing is sent", mockRep.Checks.Count == 1 && mockRep.Checks[0].Verdict == BREBCheckVerdict.Skipped);
await Admin("/_mock/reset");

// ------------------------------------------------------------------ 9. BGDCL (Bakhrabad Gas) - request builder + parser against the BGDCL simulator, both answer styles
{
    const string BB = "bgdclBillingApp/api/v1/customerBill/", BR = "bgdclBillingApp/api/v1/reconcile/";
    var bg = new HttpClient { BaseAddress = new Uri(url) };
    bg.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("bgdcl_mock:bgdcl-pass-123")));
    async Task<BGDCLParsedResponse> BGet(string u) => BGDCLResponseParser.Parse(await (await bg.GetAsync(u)).Content.ReadAsStringAsync());
    async Task<BGDCLParsedResponse> BPost(string u) => BGDCLResponseParser.Parse(await (await bg.PostAsync(BB + u, null)).Content.ReadAsStringAsync());

    foreach (var style in new[] { "envelope", "doc" })
    {
        Console.WriteLine($"\n-- 9. BGDCL, answer style: {style}");
        await bg.GetAsync("/_mock/bgdcl/style?mode=" + style);
        await Admin("/_mock/reset");
        var br = BGDCLRequestBuilder.BranchLabel("0201", "BARISAL");
        var nmRow = (await BGet(BB + BGDCLRequestBuilder.NonMeteredBill("1090NM-102894", "01711102894"))).Rows.FirstOrDefault();
        Check($"[{style}] non-metered bill is found, total 650, Is Govt = No",
              nmRow != null && BGDCLNonMeteredBill.From(nmRow).CurrentTotal == "650" && BGDCLNonMeteredBill.From(nmRow).IsGovt == "No");
        var pay = await BPost(BGDCLRequestBuilder.NonMeteredPay("KrishiBank", br, "1090NM-102894", "01711102894", 650m));
        Check($"[{style}] payment returns a TxID", !string.IsNullOrEmpty(pay.TxId), pay.Message);
        var again = await BPost(BGDCLRequestBuilder.NonMeteredPay("KrishiBank", br, "1090NM-102894", "01711102894", 650m));
        Check($"[{style}] paying the same bill again is refused (no TxID)", string.IsNullOrEmpty(again.TxId), again.Message);
        var cw = (await BGet(BR + BGDCLRequestBuilder.ReconcileByCustomer("1090NM-102894", "KrishiBank"))).Rows.FirstOrDefault();
        Check($"[{style}] custWise reconcile shows the payment (650, same TxID)",
              cw != null && BGDCLReconcileRow.From(cw).TransactionAmount.StartsWith("650") && BGDCLReconcileRow.From(cw).TransactionNumber == pay.TxId);
        var bw = (await BGet(BR + BGDCLRequestBuilder.ReconcileByBank(DateTime.Today, "KrishiBank"))).Rows.FirstOrDefault();
        Check($"[{style}] bankWise reconcile: 1 transaction, sum 650", bw != null && BGDCLReconcileRow.From(bw).NoOfTransaction == "1" && BGDCLReconcileRow.From(bw).SumOfTransaction.StartsWith("650"));
        var mm = (await BGet(BB + BGDCLRequestBuilder.MeteredBill("1090IN-100296", "01711100296"))).Rows.FirstOrDefault();
        Check($"[{style}] metered bill = 65379 (document example)", mm != null && BGDCLMeteredBill.From(mm).CurrentTotal == "65379");
        var mpay = await BPost(BGDCLRequestBuilder.MeteredPay(BGDCLMeteredPayMode.Cash, new BGDCLMeteredPayInput
            { Bank = "KrishiBank", BranchLabel = br, CustomerCode = "1090IN-100296", Mobile = "01711100296", BillYear = (DateTime.Now.Year - 1).ToString(), BillMonth = "1", Amount = 65379m }));
        Check($"[{style}] metered cash payment returns a TxID", !string.IsNullOrEmpty(mpay.TxId), mpay.Message);
        var dn = (await BGet(BB + BGDCLRequestBuilder.DemandNote("1090CM-100770", "01819393633", "DN112250"))).Rows.FirstOrDefault();
        Check($"[{style}] demand note DN112250 = 1400", dn != null && BGDCLDemandNote.From(dn).CurrentTotal == "1400");
        var dpay = await BPost(BGDCLRequestBuilder.DemandNotePay("KrishiBank", "0201", "1090CM-100770", "01819393633", "DN112250", 1400m));
        Check($"[{style}] demand note payment returns a TxID", !string.IsNullOrEmpty(dpay.TxId), dpay.Message);
        var ipay = await BPost(BGDCLRequestBuilder.MeteredPartialPay("KrishiBank", "0201", "1090CN-100819", "01919361266", 1, 1533104m));
        Check($"[{style}] installment payment returns a TxID", !string.IsNullOrEmpty(ipay.TxId), ipay.Message);
        var unk = await BGet(BB + BGDCLRequestBuilder.NonMeteredBill("1090NM-999999", "01700000000"));
        Check($"[{style}] unknown customer: no rows, a message", unk.Rows.Count == 0 && !string.IsNullOrEmpty(unk.Message), unk.Message);
        var nod = await BGet(BB + BGDCLRequestBuilder.NonMeteredBill("1090NM-100006", "01711111116"));
        Check($"[{style}] customer without dues: no rows, a message", nod.Rows.Count == 0 && !string.IsNullOrEmpty(nod.Message), nod.Message);
        var adv = await BPost(BGDCLRequestBuilder.Advance("1090NM-100006", "01711111116", 500m, "KrishiBank", br));
        Check($"[{style}] advance payment returns a TxID", !string.IsNullOrEmpty(adv.TxId), adv.Message);
        var bad = new HttpClient { BaseAddress = new Uri(url) };
        bad.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic", Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("bgdcl_mock:wrong")));
        Check($"[{style}] wrong password = HTTP 401/403", ((int)(await bad.GetAsync(BB + BGDCLRequestBuilder.NonMeteredBill("1090NM-102894", "01711102894"))).StatusCode) is 401 or 403);
    }
    var chq = BGDCLRequestBuilder.NonMeteredPayByCheque("KrishiBank", "0201-BARISAL", "1090NM-100002", "01711111112", 1250m, new DateTime(2026, 12, 21), "1848240_Sonali_Jatrabari");
    Check("cheque URL ends with /21-12-2026/1848240_Sonali_Jatrabari", chq.StartsWith("nmBillPayByCheque/") && chq.EndsWith("/21-12-2026/1848240_Sonali_Jatrabari"), chq);
    await bg.GetAsync("/_mock/bgdcl/style?mode=envelope");
    await Admin("/_mock/reset");
}

Console.WriteLine($"\n==== {pass} passed, {fail} failed ====");
return fail == 0 ? 0 : 1;

class CaptureProvider : ILoggerProvider
{
    private readonly List<string> _sink;
    public CaptureProvider(List<string> sink) { _sink = sink; }
    public ILogger CreateLogger(string category) => new L(_sink);
    public void Dispose() { }
    class L : ILogger
    {
        private readonly List<string> _s; public L(List<string> s) { _s = s; }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel l) => true;
        public void Log<TState>(LogLevel l, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> f)
        { lock (_s) _s.Add(f(state, ex) + (ex?.ToString() ?? "")); }
    }
}
class FakeEnv : IHostEnvironment
{
    public string EnvironmentName { get; set; } = "Development";
    public string ApplicationName { get; set; } = "harness";
    public string ContentRootPath { get; set; } = "";
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
}

