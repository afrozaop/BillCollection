// =====================================================================================
//  KGDCL (Karnaphuli Gas) bill collection API - simulator
//
//  Two styles of answer (one URL switches between them while the simulator runs):
//
//    doc       (default) the OFFICIAL document "KGDCL API v1.3.0" (BUET IICT):
//                bill      HTTP 200  [ { "Name": ..., "Current Total (Surch Incl.)": 650, ... } ]
//                refusal   HTTP 200  { "Message": "Invalid Customer Code." }     (KGDCL itself sometimes spells the key "Messages")
//                payment   HTTP 200  { "Message": "Congratulations, ...", "TxID": "13112017291426" }
//                no right  HTTP 401  { "Error": "You Are Unauthorized to Make This Request." }
//                custWise  today's transactions, joined with commas: [ { "Transaction Number": "a, b", "Transaction Amount": "3024, 30225" } ]
//                bankWise  [ { "Total No. of Transaction": 48, "Sum of Transaction": 54800 } ]
//                advance   only when NOTHING is due ("Customer Must Have to Pay Previous Bill First.")
//    envelope  what the OLD application expected: { "timestamp", "status", "statusCode", "message", "content": ... }
//
//  Which one the live server uses is not known: the application understands both. Run the scenarios in both styles:
//    /_mock/kgdcl/style?mode=doc        /_mock/kgdcl/style?mode=envelope
//
//    BaseUrl  : http://localhost:5099/karnaphuliapp/api/customerBill/
//    ReconUrl : http://localhost:5099/karnaphuliapp/api/reconcile/
//    HTTP Basic authentication (user / password printed at start-up)
// =====================================================================================
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

record KFault(string Mode, string When, int Remaining, int DelaySeconds);

static class KgdclMock
{
    public static string User = "kgdcl_mock";
    public static string Password = "kgdcl-pass-123";

    /// <summary>"doc" or "envelope"</summary>
    public static string Style = "doc";
    static bool Doc => Style == "doc";

    static readonly object Gate = new();
    static readonly Random Rnd = new();

    class Cust
    {
        public string Code = "", Mobile = "", Name = "", Category = "", Zone = "", BillingMonths = "", LastPay = "", IsGovt = "No";
        public decimal Surcharge, Total;
        public bool Paid;
        public bool HasDues => !Paid && Total > 0;
    }

    class Pay
    {
        public string TxId = "", Code = "", Mobile = "", Kind = "", Branch = "";
        public decimal Amount;
        public DateTime At;
    }

    // metered customers: one bill per month, the OLDEST must be paid first
    class MBill { public int Year, Month; public decimal Gas, Surcharge, Meter; public bool Paid; public decimal Total => Gas + Surcharge + Meter; }
    class MCust { public string Code = "", Mobile = "", Name = ""; public List<MBill> Bills = new(); }

    // installment customers: the OLDEST installment must be paid first
    class Inst { public int No; public decimal Amount, Surcharge; public bool Paid; public decimal Total => Amount + Surcharge; }
    class PCust { public string Code = "", Mobile = "", Name = ""; public List<Inst> Items = new(); }

    // demand notes: every one has its own code
    class DNote { public string Code = "", Details = ""; public decimal Amount; public bool Paid; }
    class DCust { public string Code = "", Mobile = "", Name = ""; public List<DNote> Notes = new(); }

    static List<MCust> metered = new();
    static List<PCust> partial = new();
    static List<DCust> demandCustomers = new();

    static List<Cust> customers = new();
    static List<Pay> pays = new();
    static Dictionary<string, KFault> faults = new();

    public static void Init(IConfiguration cfg)
    {
        User = cfg["Mock:KgdclUser"] ?? User;
        Password = cfg["Mock:KgdclPassword"] ?? Password;
        Style = (cfg["Mock:KgdclStyle"] ?? Style).ToLowerInvariant() == "envelope" ? "envelope" : "doc";
        Reset();
    }

    public static void Reset()
    {
        lock (Gate)
        {
            var months = DateTime.Now.AddMonths(-1).ToString("MMM-yyyy", CultureInfo.InvariantCulture);
            var last = new DateTime(DateTime.Now.Year, DateTime.Now.Month, DateTime.DaysInMonth(DateTime.Now.Year, DateTime.Now.Month)).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

            Cust C(string code, string mobile, string name, string cat, string zone, decimal total, decimal sur = 0, string govt = "No") =>
                new() { Code = code, Mobile = mobile, Name = name, Category = cat, Zone = zone, Total = total, Surcharge = sur, IsGovt = govt, BillingMonths = months, LastPay = last };

            customers = new List<Cust>
            {
                C("2001NM-117895", "01820421851", "MOHAMMAD ENAM",    "Domestic",   "Zone-01", 20000m),
                C("2001NM-100002", "01711111112", "RAHIM UDDIN",      "Domestic",   "Zone-01", 1250m),
                C("2001NM-100003", "01711111113", "KARIM ENTERPRISE", "Commercial", "Zone-02", 3400.50m, 25.50m, "Yes"),
                C("2001NM-100004", "01711111114", "SALMA BEGUM",      "Domestic",   "Zone-03", 780m),
                C("2001NM-100005", "01711111115", "NUR ISLAM",        "Industrial", "Zone-02", 15500m),
                C("2001NM-100006", "01711111116", "JAMAL HOSSAIN",    "Domestic",   "Zone-01", 0m),      // nothing due: an advance can be received
                C("2001NM-100007", "01711111117", "FARUK AHMED",      "Domestic",   "Zone-01", 500m),
                C("2001NM-100008", "01711111118", "LUTFA KHATUN",     "Domestic",   "Zone-02", 600m),
                C("2001NM-100009", "01711111119", "ABDUL MANNAN",     "Commercial", "Zone-02", 700m),
                C("2001NM-100010", "01711111110", "SHIRIN AKTER",     "Domestic",   "Zone-03", 800m),
                C("2001NM-100011", "01711111121", "DELOWAR HOSSAIN",  "Domestic",   "Zone-01", 0m),      // nothing due
            };
            var year = DateTime.Now.Year - 1;

            MBill B(int month, decimal gas, decimal sur, decimal meter) => new() { Year = year, Month = month, Gas = gas, Surcharge = sur, Meter = meter };

            metered = new List<MCust>
            {
                new() { Code = "2003IN-100296", Mobile = "01711100296", Name = "SONALI METAL", Bills = { B(1, 62530m, 1563m, 1286m), B(2, 58000m, 0m, 1286m), B(3, 61000m, 0m, 1286m) } },
                new() { Code = "2003IN-100297", Mobile = "01711100297", Name = "PADMA STEEL",  Bills = { B(5, 10000m, 0m, 500m) } },
                new() { Code = "2003IN-100298", Mobile = "01711100298", Name = "MEGHNA RE-ROLLING", Bills = { B(6, 50000m, 0m, 500m), B(7, 40000m, 0m, 500m) } },
                new() { Code = "2003IN-100299", Mobile = "01711100299", Name = "KARNAPHULI PLASTIC", Bills = { B(8, 20000m, 0m, 500m) } },
            };

            partial = new List<PCust>
            {
                new() { Code = "2001CN-100819", Mobile = "01919361266", Name = "HAJEE OLI CNG RE-FUILING & CONVERSION CO.",
                        Items = { new() { No = 1, Amount = 1533104m }, new() { No = 2, Amount = 1533104m }, new() { No = 3, Amount = 1533104m, Surcharge = 100m } } },
                new() { Code = "2001CN-100820", Mobile = "01919361267", Name = "NOOR CNG STATION", Items = { new() { No = 1, Amount = 50000m } } },
            };

            demandCustomers = new List<DCust>
            {
                new() { Code = "2001CM-100770", Mobile = "01819393633", Name = "MRS. JANNAT THREAD",
                        Notes = { new() { Code = "DN112250", Details = "Disconnection Fee, Unregistered Gas Bill", Amount = 1400m }, new() { Code = "DN112251", Details = "Reconnection Fee", Amount = 900m } } },
                new() { Code = "2001CM-100771", Mobile = "01819393634", Name = "ANWAR TEXTILE", Notes = { new() { Code = "DN200001", Details = "Security Deposit", Amount = 500m } } },
            };

            pays = new List<Pay>();
            faults = new Dictionary<string, KFault>();
        }
    }

    // ------------------------------------------------------------------ answers in the two styles

    static string EpochMs() => ((long)(DateTime.UtcNow - DateTime.UnixEpoch).TotalMilliseconds).ToString(CultureInfo.InvariantCulture);

    static IResult Envelope(int http, string status, string statusCode, string message, JsonNode? content = null)
    {
        var o = new JsonObject { ["timestamp"] = EpochMs(), ["status"] = status, ["statusCode"] = statusCode, ["message"] = message };
        if (content != null) o["content"] = content;
        return Results.Json(o, statusCode: http);
    }

    /// <summary>A refusal: document = HTTP 200 + {"Message": ...}; envelope = an error status.</summary>
    static IResult Refuse(string docMessage, int envHttp, string envStatus, string envMessage, string docKey = "Message") =>
        Doc ? Results.Json(new JsonObject { [docKey] = docMessage }, statusCode: 200)
            : Envelope(envHttp, envStatus, envHttp.ToString(CultureInfo.InvariantCulture), envMessage);

    static IResult Unauthorized() =>
        Doc ? Results.Json(new JsonObject { ["Error"] = "You Are Unauthorized to Make This Request." }, statusCode: 401)
            : Envelope(401, "UNAUTHORIZED", "401", "Unauthorized");

    static IResult Paid(string message, string txId) =>
        Doc ? Results.Json(new JsonObject { ["Message"] = message, ["TxID"] = txId }, statusCode: 200)
            : Envelope(200, "OK", "200", message, new JsonObject { ["txId"] = txId });

    static string NewTxId() =>
        Doc ? DateTime.Now.ToString("ddMMyyyy") + string.Concat(Enumerable.Range(0, 6).Select(_ => Rnd.Next(10)))        // 13112017291426
            : DateTime.Now.ToString("ddMMyy") + string.Concat(Enumerable.Range(0, 12).Select(_ => Rnd.Next(10)));        // 101018273973342394

    static bool Authorized(HttpContext c)
    {
        var h = c.Request.Headers.Authorization.ToString();
        if (!h.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return false;
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(h[6..].Trim())) == $"{User}:{Password}"; }
        catch { return false; }
    }

    static bool Money(string text, out decimal v) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out v);

    static string Amt(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ one-shot faults

    static KFault? TakeFault(string key)
    {
        lock (Gate)
        {
            if (!faults.TryGetValue(key, out var f)) return null;
            if (f.Remaining <= 1) faults.Remove(key); else faults[key] = f with { Remaining = f.Remaining - 1 };
            return f;
        }
    }

    static async Task<IResult?> ApplyFault(KFault f, HttpContext c)
    {
        switch (f.Mode)
        {
            case "timeout":
                await Task.Delay(TimeSpan.FromSeconds(f.DelaySeconds), c.RequestAborted);
                return null;
            case "body500":      // envelope: HTTP 200 with statusCode 500 inside.  document: a plain HTTP 500
                return Doc ? Results.Json(new JsonObject { ["Error"] = "Internal Server Error" }, statusCode: 500)
                           : Envelope(200, "OK", "500", "Internal Server Error");
            case "reject":
                return Doc ? Results.Json(new JsonObject { ["Message"] = "We Are Unable to Process Your Bill, Please Recheck Bill Amount." }, statusCode: 200)
                           : Envelope(400, "BAD_REQUEST", "400", "Payment refused by KGDCL");
            case "http503":
                return Results.Json(new JsonObject { [Doc ? "Error" : "message"] = "Service unavailable" }, statusCode: 503);
            case "empty200":     // HTTP 200 and nothing in it
                return Results.Content(string.Empty, "application/json", statusCode: 200);
            case "garbage":
                return Results.Content("<html><body>502 Bad Gateway (simulated)</body></html>", "text/html", statusCode: 502);
            default:
                return null;
        }
    }

    /// <summary>One call with the fault handling: before = not processed, after = processed but the caller never learns.</summary>
    static async Task<IResult> Run(HttpContext c, string faultKey, Func<IResult> handler)
    {
        if (!Authorized(c)) return Unauthorized();

        var f = TakeFault(faultKey);

        if (f is { When: "before" })
        {
            var r = await ApplyFault(f, c);
            if (r != null) return r;
        }

        IResult result;
        lock (Gate) result = handler();

        if (f is { When: "after" })
        {
            var r = await ApplyFault(f, c);
            if (r != null) return r;
        }

        return result;
    }

    // ------------------------------------------------------------------ business rules

    /// <summary>null = fine; otherwise the refusal.</summary>
    static IResult? Lookup(string code, string mobile, out Cust? customer, string mobileMismatchDocKey = "Message", string? mobileMismatchDoc = null)
    {
        customer = customers.FirstOrDefault(x => x.Code == code);

        if (customer == null)
            return Refuse("Invalid Customer Code.", 404, "NOT_FOUND", "Customer not found");

        if (customer.Mobile != mobile)
            return Refuse(mobileMismatchDoc ?? "Mobile Number Did Not Match For The Customer.", 404, "NOT_FOUND", "Customer not found", mobileMismatchDocKey);

        return null;
    }

    static IResult Bill(string code, string mobile)
    {
        var refusal = Lookup(code, mobile, out var c);
        if (refusal != null) return refusal;

        if (!c!.HasDues) return Refuse("Customer Has No Dues.", 400, "BAD_REQUEST", "Bill already paid");

        if (Doc)
            return Results.Json(new JsonArray(new JsonObject
            {
                ["Name"] = c.Name,
                ["Current Total (Surch Incl.)"] = c.Total,
                ["Surcharge Amount"] = c.Surcharge,
                ["Last Payment Date"] = c.LastPay,
                ["Is Govt."] = c.IsGovt
            }));

        return Envelope(200, "OK", "200", "Success", new JsonArray(new JsonObject
        {
            ["NAME"] = c.Name,
            ["Current Total(Surch Incl.)"] = c.Total,
            ["Surcharge Amount"] = c.Surcharge,
            ["Last Payment Date"] = c.LastPay,
            ["Is Govt."] = c.IsGovt,
            ["Category"] = c.Category,
            ["Zone"] = c.Zone,
            ["Billing Months"] = c.BillingMonths
        }));
    }

    static IResult BookPayment(string kind, string message, string code, string mobile, decimal amount, string branch)
    {
        var p = new Pay { TxId = NewTxId(), Code = code, Mobile = mobile, Kind = kind, Amount = amount, Branch = branch, At = DateTime.Now };
        pays.Add(p);
        return Paid(message, p.TxId);
    }

    static IResult PayBill(string branch, string code, string mobile, string amountText)
    {
        // the document names the KGDCL's own (misspelt) key for this refusal
        var refusal = Lookup(code, mobile, out var c, "Messages", "Please Provide a Valid Customer Code or Check Phone Number.");
        if (refusal != null) return refusal;

        if (!Money(amountText, out var amount) || amount <= 0)
            return Refuse("We Are Unable to Process Your Bill, Please Recheck Bill Amount.", 400, "BAD_REQUEST", "Invalid amount");
        if (!c!.HasDues)
            return Refuse("Customer Already Paid the Bill.", 400, "BAD_REQUEST", "Bill already paid");
        if (amount != c.Total)
            return Refuse("We Are Unable to Process Your Bill, Please Recheck Bill Amount.", 400, "BAD_REQUEST", "Amount does not match the bill amount");

        c.Paid = true;
        return BookPayment("NM", "Congratulations, You Have Successfully Paid the Bill.", code, mobile, amount, branch);
    }

    static IResult Advance(string branch, string code, string mobile, string amountText)
    {
        var refusal = Lookup(code, mobile, out var c, "Messages", "Please Provide a Valid Customer Code or Check Phone Number.");
        if (refusal != null) return refusal;

        if (!Money(amountText, out var amount) || amount <= 0)
            return Refuse("Invalid amount", 400, "BAD_REQUEST", "Invalid amount");

        // document 1.3: "To pay advance bill, customer must have zero (0) bill payable"
        if (Doc && c!.HasDues)
            return Refuse("Customer Must Have to Pay Previous Bill First.", 400, "BAD_REQUEST", "Customer Must Have to Pay Previous Bill First.");

        return BookPayment("AD", "Advance Payment Transaction Successfully Done.", code, mobile, amount, branch);
    }

    // ------------------------------------------------------------------ metered / installment / demand note

    static IResult? Known<T>(IEnumerable<T> list, Func<T, string> code, Func<T, string> mobile, string c, string m, out T? found,
                             string mobileKey = "Message", string? mobileMessage = null) where T : class
    {
        found = list.FirstOrDefault(x => code(x) == c);
        if (found == null) return Refuse("Invalid Customer Code.", 404, "NOT_FOUND", "Customer not found");
        if (mobile(found) != m) return Refuse(mobileMessage ?? "Mobile Number Did Not Match For The Customer.", 404, "NOT_FOUND", "Customer not found", mobileKey);
        return null;
    }

    static IResult ListReply(JsonObject row) =>
        Doc ? Results.Json(new JsonArray(row)) : Envelope(200, "OK", "200", "Success", new JsonArray(row));

    static IResult MeteredBill(string code, string mobile)
    {
        var refusal = Known(metered, x => x.Code, x => x.Mobile, code, mobile, out var c);
        if (refusal != null) return refusal;

        var bill = c!.Bills.FirstOrDefault(b => !b.Paid);
        if (bill == null) return Refuse("Customer Has No Dues.", 400, "BAD_REQUEST", "Bill already paid");

        return ListReply(new JsonObject
        {
            ["Customer Name"] = c.Name,
            ["Bill Month"] = CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(bill.Month),
            ["Bill Year"] = bill.Year,
            ["Gas Bill"] = bill.Gas,
            ["Surcharge"] = bill.Surcharge,
            ["Meter Charge"] = bill.Meter,
            ["Total Bill Amount"] = bill.Total,
            ["Last Payment Date"] = new DateTime(bill.Year, bill.Month, 1).AddMonths(2).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
        });
    }

    /// <summary>The dates of a chalan / pay order: dd-mm-yyyy ("31-1-2017" is as good as "31-01-2017").</summary>
    static bool DateOk(string text) =>
        DateTime.TryParseExact(text, new[] { "dd-MM-yyyy", "d-M-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    static IResult MeteredPay(string branch, string code, string mobile, string yearText, string monthText, string amountText, string? aitText = null)
    {
        var refusal = Known(metered, x => x.Code, x => x.Mobile, code, mobile, out var c, "Messages", "Please Provide a Valid Customer Code or Check Phone Number.");
        if (refusal != null) return refusal;

        if (!int.TryParse(yearText, out var year) || !int.TryParse(monthText, out var month) || !Money(amountText, out var amount))
            return Refuse("Incorrect Bill Amount, Please Recheck.", 400, "BAD_REQUEST", "Invalid input");

        // chalan / pay order: the cash (billAmount) and the source tax (aitAmount) together are the bill (document 2.3: 60000 + 5379 = 65379)
        var ait = 0m;
        if (aitText != null && !Money(aitText, out ait))
            return Refuse("Incorrect Bill Amount, Please Recheck.", 400, "BAD_REQUEST", "Invalid input");

        var bill = c!.Bills.FirstOrDefault(b => b.Year == year && b.Month == month);
        if (bill == null) return Refuse("Incorrect Bill Amount, Please Recheck.", 400, "BAD_REQUEST", "No such bill");
        if (bill.Paid) return Refuse($"Customer Already Paid the Bill for bill month {month}, Bill Year {year}", 400, "BAD_REQUEST", "Bill already paid");
        if (c.Bills.Any(b => !b.Paid && (b.Year < year || (b.Year == year && b.Month < month))))
            return Refuse("Clear Previous Month Bill First", 400, "BAD_REQUEST", "Clear Previous Month Bill First");
        if (amount + ait != bill.Total) return Refuse("Incorrect Bill Amount, Please Recheck.", 400, "BAD_REQUEST", "Amount does not match the bill amount");

        bill.Paid = true;
        // what KGDCL books is the cash (billAmount)
        return BookPayment("MM", "Congratulations, You Have Successfully Paid the Bill.", code, mobile, amount, branch);
    }

    static IResult PartialBill(string code, string mobile)
    {
        var refusal = Known(partial, x => x.Code, x => x.Mobile, code, mobile, out var c);
        if (refusal != null) return refusal;

        var item = c!.Items.FirstOrDefault(i => !i.Paid);
        if (item == null) return Refuse("Customer has no installment dues.", 400, "BAD_REQUEST", "No installment dues");

        return ListReply(new JsonObject
        {
            ["Customer Name"] = c.Name,
            ["Installment No"] = item.No,
            ["Installment Amount"] = item.Amount,
            ["Surcharge"] = item.Surcharge,
            ["Total Bill Amount"] = item.Total,
            ["Last Payment Date"] = DateTime.Today.AddDays(20).ToString("dd-MM-yyyy", CultureInfo.InvariantCulture)
        });
    }

    static IResult PartialPay(string branch, string code, string mobile, string noText, string amountText)
    {
        var refusal = Known(partial, x => x.Code, x => x.Mobile, code, mobile, out var c, "Messages", "Please Provide a Valid Customer Code or Check Phone Number.");
        if (refusal != null) return refusal;

        if (!int.TryParse(noText, out var no) || !Money(amountText, out var amount))
            return Refuse("Incorrect Installment Amount, Please Recheck.", 400, "BAD_REQUEST", "Invalid input");

        var item = c!.Items.FirstOrDefault(i => i.No == no);
        if (item == null) return Refuse("Incorrect Installment Amount, Please Recheck.", 400, "BAD_REQUEST", "No such installment");
        if (item.Paid) return Refuse($"Customer Already Paid the Installment No. {no}", 400, "BAD_REQUEST", "Already paid");
        if (c.Items.Any(i => !i.Paid && i.No < no)) return Refuse("Clear Previous Installment First", 400, "BAD_REQUEST", "Clear Previous Installment First");
        // ASSUMPTION: the amount to pay is "Total Bill Amount" (installment + surcharge); the document only says "installment amount"
        if (amount != item.Total) return Refuse("Incorrect Installment Amount, Please Recheck.", 400, "BAD_REQUEST", "Amount does not match");

        item.Paid = true;
        return BookPayment("MP", "Congratulations, You Have Successfully Paid the Installment.", code, mobile, amount, branch);
    }

    static IResult DemandNoteBill(string code, string mobile, string dnCode)
    {
        var refusal = Known(demandCustomers, x => x.Code, x => x.Mobile, code, mobile, out var c);
        if (refusal != null) return refusal;

        if (c!.Notes.All(n => n.Paid)) return Refuse("All Demand Notes are paid.", 400, "BAD_REQUEST", "All paid");

        var note = c.Notes.FirstOrDefault(n => n.Code == dnCode);
        if (note == null) return Refuse("Demand Note Code not Available.", 404, "NOT_FOUND", "Demand note not found");

        return ListReply(new JsonObject
        {
            ["Name"] = c.Name,
            ["Demand Note Details"] = note.Details,
            ["Total Amount"] = note.Amount,
            ["Status"] = note.Paid ? "Paid" : "Unpaid"
        });
    }

    static IResult DemandNotePay(string branch, string code, string mobile, string dnCode, string amountText)
    {
        var refusal = Known(demandCustomers, x => x.Code, x => x.Mobile, code, mobile, out var c, "Messages", "Please Provide a Valid Customer Code or Check Phone Number.");
        if (refusal != null) return refusal;

        if (c!.Notes.All(n => n.Paid)) return Refuse("All Demand Notes are paid.", 400, "BAD_REQUEST", "All paid");

        var note = c.Notes.FirstOrDefault(n => n.Code == dnCode);
        if (note == null) return Refuse("Wrong Demand Note Code.", 404, "NOT_FOUND", "Demand note not found");
        if (note.Paid) return Refuse("This Demand Note is Already Paid.", 400, "BAD_REQUEST", "Already paid");
        if (!Money(amountText, out var amount) || amount != note.Amount)
            return Refuse("Incorrect Demand Note Amount, Please Recheck.", 400, "BAD_REQUEST", "Amount does not match");

        note.Paid = true;
        return BookPayment("DN", "Congratulations, You Have Successfully Paid the Demand Note.", code, mobile, amount, branch);
    }

    static IResult CustWise(string code)
    {
        // every kind of customer (non-metered, metered, installment, demand note) is known to the reconcile
        var known = customers.Any(x => x.Code == code) || metered.Any(x => x.Code == code)
                    || partial.Any(x => x.Code == code) || demandCustomers.Any(x => x.Code == code);
        if (!known) return Refuse("Invalid Customer Code.", 404, "NOT_FOUND", "Customer not found");

        var today = pays.Where(p => p.Code == code && p.At.Date == DateTime.Today).OrderBy(p => p.At).ToList();

        if (Doc)
        {
            if (today.Count == 0) return Results.Json(new JsonArray());

            return Results.Json(new JsonArray(new JsonObject
            {
                ["Transaction Number"] = string.Join(", ", today.Select(p => p.TxId)),
                ["Transaction Amount"] = string.Join(", ", today.Select(p => Amt(p.Amount)))
            }));
        }

        // envelope: the latest payment only, "N/A" when there is none
        var last = today.LastOrDefault();
        return Envelope(200, "OK", "200", "Success", new JsonArray(new JsonObject
        {
            ["Total No. of Transaction"] = today.Count.ToString(CultureInfo.InvariantCulture),
            ["Sum of Transaction"] = today.Sum(p => p.Amount).ToString("0.00", CultureInfo.InvariantCulture),
            ["Transaction Number"] = last != null ? last.TxId : "N/A",
            ["Transaction Amount"] = last != null ? last.Amount.ToString("0.00", CultureInfo.InvariantCulture) : "0.00"
        }));
    }

    static IResult BankWise(string date)
    {
        if (!DateTime.TryParseExact(date, new[] { "dd-MM-yyyy", "d-M-yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date");

        if (Doc && (DateTime.Today - day.Date).TotalDays > 7)
            return Refuse("Input date must be within 7 days of current date.", 400, "BAD_REQUEST", "Invalid date");

        var list = pays.Where(p => p.At.Date == day.Date).ToList();
        var row = new JsonObject { ["Total No. of Transaction"] = list.Count, ["Sum of Transaction"] = list.Sum(p => p.Amount) };

        return Doc ? Results.Json(new JsonArray(row)) : Envelope(200, "OK", "200", "Success", new JsonArray(row));
    }

    // ------------------------------------------------------------------ routes

    public static void Banner(string baseUrl)
    {
        Console.WriteLine(" ------------------------------------------------------------");
        Console.WriteLine(" KGDCL (Karnaphuli Gas) API");
        Console.WriteLine($"   BaseUrl  : {baseUrl}/customerBill/");
        Console.WriteLine($"   ReconUrl : {baseUrl}/reconcile/");
        Console.WriteLine($"   UserId   : {User}    Password: {Password}    BankName: Krishi (any)");
        Console.WriteLine($"   Answers  : '{Style}' style   (doc = official document v1.3.0, envelope = old application)   switch: /_mock/kgdcl/style?mode=doc|envelope");
        Console.WriteLine("   Test customers (code / mobile):");
        Console.WriteLine("     2001NM-117895 / 01820421851   20000.00     2001NM-100002 / 01711111112   1250.00");
        Console.WriteLine("     2001NM-100003 / 01711111113   3400.50      2001NM-100004 / 01711111114    780.00");
        Console.WriteLine("     2001NM-100005 / 01711111115  15500.00     2001NM-100006 / 01711111116   NO DUES (advance only)");
        Console.WriteLine("     2001NM-100007..100010 / 0171111111(7,8,9,0)  500 / 600 / 700 / 800      2001NM-100011 / 01711111121  NO DUES");
        Console.WriteLine("   Metered     2003IN-100296 / 01711100296  (3 months due: oldest first)    2003IN-100297 / 01711100297  (1 month)");
        Console.WriteLine("   Metered     2003IN-100298 / 01711100298  (June 50,500 + July 40,500: for Chalan / Pay Order with AIT)");
        Console.WriteLine("   Installment 2001CN-100819 / 01919361266  (3 installments)    2001CN-100820 / 01919361267  (1)");
        Console.WriteLine("   Demand note 2001CM-100770 / 01819393633  DN112250 (1400), DN112251 (900)    2001CM-100771 / 01819393634  DN200001 (500)");
        Console.WriteLine("   State / faults: /_mock/kgdcl   /_mock/kgdcl/fault");
    }

    public static void Map(WebApplication app)
    {
        const string api = "/karnaphuliapp/api/customerBill";
        const string rec = "/karnaphuliapp/api/reconcile";

        app.MapGet($"{api}/nmCustCode/{{code}}/{{mobile}}", (HttpContext c, string code, string mobile) =>
            Run(c, "bill", () => Bill(code, mobile)));

        app.MapPost($"{api}/nmBillPay/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{amount}}", (HttpContext c, string bank, string branch, string code, string mobile, string amount) =>
            Run(c, "pay", () => PayBill(branch, code, mobile, amount)));

        app.MapPost($"{api}/advancePayment/{{code}}/{{mobile}}/{{amount}}/{{bank}}/{{branch}}", (HttpContext c, string code, string mobile, string amount, string bank, string branch) =>
            Run(c, "pay", () => Advance(branch, code, mobile, amount)));

        app.MapGet($"{api}/meteredCustomer/single/{{code}}/{{mobile}}", (HttpContext c, string code, string mobile) =>
            Run(c, "bill", () => MeteredBill(code, mobile)));

        app.MapPost($"{api}/meteredCustomer/billPay/single/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{year}}/{{month}}/{{amount}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string year, string month, string amount) =>
                Run(c, "pay", () => MeteredPay(branch, code, mobile, year, month, amount)));

        app.MapPost($"{api}/meteredCustomer/billPay/singleWithChalan/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{year}}/{{month}}/{{amount}}/{{ait}}/{{chalanNo}}/{{chalanDate}}/{{chalanBank}}/{{chalanBranch}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string year, string month, string amount, string ait, string chalanNo, string chalanDate, string chalanBank, string chalanBranch) =>
                Run(c, "pay", () => DateOk(chalanDate)
                    ? MeteredPay(branch, code, mobile, year, month, amount, ait)
                    : Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date")));

        app.MapPost($"{api}/meteredCustomer/billPay/singleWithPayorder/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{year}}/{{month}}/{{amount}}/{{ait}}/{{poNo}}/{{poDate}}/{{poBank}}/{{poBranch}}/{{poAuth}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string year, string month, string amount, string ait, string poNo, string poDate, string poBank, string poBranch, string poAuth) =>
                Run(c, "pay", () => DateOk(poDate) && DateOk(poAuth)
                    ? MeteredPay(branch, code, mobile, year, month, amount, ait)
                    : Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date")));

        // ---- paid with a cheque (document 1.4, 2.5, 2.6, 2.7): the bank calls these AFTER the cheque has cleared; chequePayDate = the day it was handed in
        app.MapPost($"{api}/nmBillPayByCheque/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{amount}}/{{chequeDate}}/{{details}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string amount, string chequeDate, string details) =>
                Run(c, "pay", () => DateOk(chequeDate)
                    ? PayBill(branch, code, mobile, amount)
                    : Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date")));

        app.MapPost($"{api}/meteredCustomer/billPayByCheque/single/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{year}}/{{month}}/{{amount}}/{{chequeDate}}/{{details}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string year, string month, string amount, string chequeDate, string details) =>
                Run(c, "pay", () => DateOk(chequeDate)
                    ? MeteredPay(branch, code, mobile, year, month, amount)
                    : Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date")));

        app.MapPost($"{api}/meteredCustomer/billPayByCheque/singleWithChalan/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{year}}/{{month}}/{{amount}}/{{ait}}/{{chalanNo}}/{{chalanDate}}/{{chalanBank}}/{{chalanBranch}}/{{chequeDate}}/{{details}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string year, string month, string amount, string ait, string chalanNo, string chalanDate, string chalanBank, string chalanBranch, string chequeDate, string details) =>
                Run(c, "pay", () => DateOk(chalanDate) && DateOk(chequeDate)
                    ? MeteredPay(branch, code, mobile, year, month, amount, ait)
                    : Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date")));

        app.MapPost($"{api}/meteredCustomer/billPayByCheque/singleWithPayorder/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{year}}/{{month}}/{{amount}}/{{ait}}/{{poNo}}/{{poDate}}/{{poBank}}/{{poBranch}}/{{poAuth}}/{{chequeDate}}/{{details}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string year, string month, string amount, string ait, string poNo, string poDate, string poBank, string poBranch, string poAuth, string chequeDate, string details) =>
                Run(c, "pay", () => DateOk(poDate) && DateOk(poAuth) && DateOk(chequeDate)
                    ? MeteredPay(branch, code, mobile, year, month, amount, ait)
                    : Refuse("Invalid Date Format.", 400, "BAD_REQUEST", "Invalid date")));

        app.MapGet($"{api}/meteredPartial/single/{{code}}/{{mobile}}", (HttpContext c, string code, string mobile) =>
            Run(c, "bill", () => PartialBill(code, mobile)));

        app.MapPost($"{api}/meteredPartial/billPay/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{no}}/{{amount}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string no, string amount) =>
                Run(c, "pay", () => PartialPay(branch, code, mobile, no, amount)));

        app.MapGet($"{api}/demandNote/{{code}}/{{mobile}}/{{dn}}", (HttpContext c, string code, string mobile, string dn) =>
            Run(c, "bill", () => DemandNoteBill(code, mobile, dn)));

        app.MapPost($"{api}/payDemandNote/{{bank}}/{{branch}}/{{code}}/{{mobile}}/{{dn}}/{{amount}}",
            (HttpContext c, string bank, string branch, string code, string mobile, string dn, string amount) =>
                Run(c, "pay", () => DemandNotePay(branch, code, mobile, dn, amount)));

        // the document has no trailing slash, the old application sent one: ASP.NET routing accepts both on this one route
        app.MapGet($"{rec}/custWise/{{code}}/{{bank}}", (HttpContext c, string code, string bank) =>
            Run(c, "recon", () => CustWise(code)));

        app.MapGet($"{rec}/bankWise/{{date}}/{{bank}}", (HttpContext c, string date, string bank) =>
            Run(c, "recon", () => BankWise(date)));

        // admin
        app.MapMethods("/_mock/kgdcl", new[] { "GET" }, () =>
        {
            lock (Gate)
                return Results.Json(new
                {
                    style = Style,
                    customers = customers.Select(c => new { c.Code, c.Mobile, c.Name, c.Total, c.Paid, c.HasDues }),
                    metered = metered.Select(c => new { c.Code, c.Name, unpaid = c.Bills.Where(b => !b.Paid).Select(b => $"{b.Month}/{b.Year}") }),
                    installments = partial.Select(c => new { c.Code, c.Name, unpaid = c.Items.Where(i => !i.Paid).Select(i => i.No) }),
                    demandNotes = demandCustomers.Select(c => new { c.Code, c.Name, unpaid = c.Notes.Where(n => !n.Paid).Select(n => n.Code) }),
                    payments = pays.Select(p => new { p.TxId, p.Code, p.Mobile, p.Kind, p.Amount, p.Branch, at = p.At.ToString("yyyy-MM-dd HH:mm:ss") }),
                    armedFaults = faults
                });
        });

        // /_mock/kgdcl/style?mode=doc|envelope
        app.MapMethods("/_mock/kgdcl/style", new[] { "GET", "POST" }, (string mode) =>
        {
            lock (Gate)
            {
                Style = mode.ToLowerInvariant() == "envelope" ? "envelope" : "doc";
                return Results.Json(new { style = Style });
            }
        });

        // /_mock/kgdcl/fault?endpoint=pay|bill|recon&mode=timeout|body500|reject|http503|empty200|garbage&when=before|after&count=1&delay=15
        app.MapMethods("/_mock/kgdcl/fault", new[] { "GET", "POST" }, (string endpoint, string mode, string? when, int? count, int? delay) =>
        {
            lock (Gate)
            {
                faults[endpoint.ToLowerInvariant()] = new KFault(mode.ToLowerInvariant(), (when ?? "after").ToLowerInvariant(), count ?? 1, delay ?? 15);
                return Results.Json(new { armed = endpoint, mode, when = when ?? "after", count = count ?? 1 });
            }
        });
    }
}
