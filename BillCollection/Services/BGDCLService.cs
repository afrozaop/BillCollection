using System.Globalization;
using System.Text.RegularExpressions;
using BillCollection.Interfaces;
using BillCollection.Models;
using BillCollection.Models.BGDCL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    public class BGDCLService : IBGDCLService
    {
        private const string StSuccess = "Success";
        private const string StFailed = "Failed";
        private const string StPending = "Pending";

        private static readonly Regex CodePattern = new(@"^[A-Za-z0-9\-]{3,20}$", RegexOptions.Compiled);
        private static readonly Regex MobilePattern = new(@"^\d{11}$", RegexOptions.Compiled);

        private readonly IBGDCLApiClient _api;
        private readonly BGDCLOptions _options;
        private readonly ApplicationDbContext _context;
        private readonly IMemoryCache _cache;
        private readonly ILogger<BGDCLService> _logger;

        public BGDCLService(
            IBGDCLApiClient api,
            IOptions<BGDCLOptions> options,
            ApplicationDbContext context,
            IMemoryCache cache,
            ILogger<BGDCLService> logger)
        {
            _api = api;
            _options = options.Value;
            _context = context;
            _cache = cache;
            _logger = logger;
        }

        public bool IsMockMode => _options.UseMock;

        // ------------------------------------------------------------------ helpers

        private static readonly Regex DnPattern = new(@"^[A-Za-z0-9\-]{2,30}$", RegexOptions.Compiled);

        private static string BillKey(int branchId, string? username, string billType, string code, string mobile, string? demandNote) =>
            $"bgdcl-bill|{billType}|{branchId}|{username}|{code}|{mobile}|{demandNote}";

        private static string Trim(string? value, int max) =>
            string.IsNullOrEmpty(value) ? string.Empty : (value.Length <= max ? value : value[..max]);

        /// <summary>For optional columns: what BGDCL did not send is NULL, not an empty text.</summary>
        private static string? TrimOrNull(string? value, int max) =>
            string.IsNullOrWhiteSpace(value) ? null : (value.Length <= max ? value : value[..max]);

        public static bool TryParseMoney(string? text, out decimal value) =>
            decimal.TryParse(text?.Replace("Tk", "").Replace(",", "").Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out value);

        private static decimal? MoneyOrNull(string? text) => TryParseMoney(text, out var v) ? v : null;

        private static (string Code, string Mobile) ValidateCustomer(string? customerCode, string? mobileNo)
        {
            var code = customerCode?.Trim() ?? string.Empty;
            var mobile = mobileNo?.Trim() ?? string.Empty;

            if (!CodePattern.IsMatch(code))
                throw new Exception("Customer code may contain letters, digits and '-' only (3 to 20 characters).");
            if (!MobilePattern.IsMatch(mobile))
                throw new Exception("Mobile no must contain 11 digits.");

            return (code, mobile);
        }

        private static string NormalizeType(string? billType)
        {
            var type = (billType ?? "NM").Trim().ToUpperInvariant();
            if (type != "NM" && type != "MM" && type != "MP" && type != "DN")
                throw new Exception("Please select a bill type.");
            return type;
        }

        // Test customers of the built-in test mode (UseMock = true); key = type|code|mobile|demand note
        private static readonly Dictionary<string, Func<BGDCLBillView>> MockBills = new()
        {
            ["NM|2001NM-117895|01820421851|"] = () => new() { Name = "MOHAMMAD ENAM", Category = "Domestic", Zone = "Zone-01", BillingMonths = "Sep-2026", SurchargeAmount = "0", LastPaymentDate = "30-11-2026", IsGovt = "No", CurrentTotal = 20000m },
            ["NM|2001NM-100002|01711111112|"] = () => new() { Name = "RAHIM UDDIN", Category = "Domestic", Zone = "Zone-01", BillingMonths = "Oct-2026", SurchargeAmount = "0", LastPaymentDate = "30-11-2026", IsGovt = "No", CurrentTotal = 1250m },
            ["NM|2001NM-100003|01711111113|"] = () => new() { Name = "KARIM ENTERPRISE", Category = "Commercial", Zone = "Zone-02", BillingMonths = "Oct-2026", SurchargeAmount = "25.50", LastPaymentDate = "30-11-2026", IsGovt = "Yes", CurrentTotal = 3400.50m },
            ["MM|2003IN-100296|01711100296|"] = () => new() { BillType = "MM", Name = "SONALI METAL", BillMonth = "January", BillYear = "2026", GasBill = 62530m, SurchargeAmount = "1563", MeterCharge = 1286m, LastPaymentDate = "17-03-2026", CurrentTotal = 65379m },
            ["MP|2001CN-100819|01919361266|"] = () => new() { BillType = "MP", Name = "HAJEE OLI CNG RE-FUILING", InstallmentNo = 1, InstallmentAmount = 1533104m, SurchargeAmount = "0", LastPaymentDate = "01-12-2026", CurrentTotal = 1533104m },
            ["DN|2001CM-100770|01819393633|DN112250"] = () => new() { BillType = "DN", Name = "MRS. JANNAT THREAD", DemandNoteCode = "DN112250", DemandNoteDetails = "Disconnection Fee, Unregistered Gas Bill", DemandNoteStatus = "Unpaid", CurrentTotal = 1400m }
        };

        private static BGDCLBillView MockBill(string type, string code, string mobile, string? demandNote)
        {
            if (!MockBills.TryGetValue($"{type}|{code}|{mobile}|{demandNote}", out var make))
                throw new Exception("Customer not found (test mode: try 2001NM-117895 / 01820421851, metered 2003IN-100296 / 01711100296, " +
                                    "installment 2001CN-100819 / 01919361266, demand note 2001CM-100770 / 01819393633 / DN112250).");

            var bill = make();
            bill.BillType = type;
            bill.CustomerCode = code;
            bill.MobileNo = mobile;
            return bill;
        }

        // ------------------------------------------------------------------ 1. bill query

        public Task<BGDCLBillView> QueryNonMeteredAsync(
            int branchId, string customerCode, string mobileNo, string? username,
            CancellationToken cancellationToken = default) =>
            QueryBillAsync(branchId, "NM", customerCode, mobileNo, null, username, cancellationToken);

        public async Task<BGDCLBillView> QueryBillAsync(
            int branchId, string billType, string customerCode, string mobileNo, string? demandNoteCode, string? username,
            CancellationToken cancellationToken = default)
        {
            var type = NormalizeType(billType);
            var (code, mobile) = ValidateCustomer(customerCode, mobileNo);

            string? demandNote = null;
            if (type == "DN")
            {
                demandNote = demandNoteCode?.Trim();
                if (string.IsNullOrEmpty(demandNote) || !DnPattern.IsMatch(demandNote))
                    throw new Exception("Demand note code is required (letters, digits and '-' only).");
            }

            var bill = _options.UseMock
                ? MockBill(type, code, mobile, demandNote)
                : await FetchBillAsync(type, code, mobile, demandNote, cancellationToken);

            bill.Notice = bill.HasDues
                ? await FindBlockingPaymentAsync(bill, "CA", bill.CurrentTotal, cancellationToken)
                : await FindBlockingPaymentAsync(bill, "AD", 0m, cancellationToken)
                  ?? "BGDCL says this customer has no dues, so only an advance payment can be received.";

            _cache.Set(BillKey(branchId, username, type, code, mobile, demandNote), bill, TimeSpan.FromMinutes(10));

            return bill;
        }

        /// <summary>The first record of a bill query; BGDCL's refusals ({"Message": ...} with HTTP 200) become the error shown.</summary>
        private static T RequireItem<T>(BGDCLApiResult<BGDCLListResponse<T>> r) where T : class
        {
            if (!r.IsHttpSuccess)
                throw new Exception(r.Describe());

            return r.Data?.Content?.FirstOrDefault()
                ?? throw new Exception(string.IsNullOrWhiteSpace(r.Message) ? "BGDCL returned no bill for this customer." : r.Message);
        }

        private async Task<BGDCLBillView> FetchBillAsync(string type, string code, string mobile, string? demandNote, CancellationToken ct)
        {
            switch (type)
            {
                case "MM":
                {
                    // BGDCL returns the OLDEST month with a bill due; older months must be paid first
                    var item = RequireItem(await _api.GetMeteredBillAsync(code, mobile, ct));

                    if (!TryParseMoney(item.CurrentTotal, out var total))
                        throw new Exception("BGDCL returned a bill whose amount cannot be read.");

                    return new BGDCLBillView
                    {
                        BillType = "MM", CustomerCode = code, MobileNo = mobile, Name = item.Name ?? string.Empty,
                        BillMonth = item.BillMonth, BillYear = item.BillYear, GasBill = MoneyOrNull(item.GasBill),
                        MeterCharge = MoneyOrNull(item.MeterCharge), SurchargeAmount = item.SurchargeAmount,
                        LastPaymentDate = item.LastPaymentDate, Category = item.Category, Zone = item.Zone, IsGovt = item.IsGovt,
                        CurrentTotal = total
                    };
                }

                case "MP":
                {
                    // the OLDEST installment first
                    var item = RequireItem(await _api.GetMeteredPartialBillAsync(code, mobile, ct));

                    if (!int.TryParse(item.InstallmentNo, out var no))
                        throw new Exception("BGDCL returned an installment whose number cannot be read.");

                    var installment = MoneyOrNull(item.InstallmentAmount);
                    var surcharge = MoneyOrNull(item.SurchargeAmount) ?? 0m;
                    var total = MoneyOrNull(item.CurrentTotal) ?? (installment.HasValue ? installment.Value + surcharge : (decimal?)null);

                    if (total == null)
                        throw new Exception("BGDCL returned an installment whose amount cannot be read.");

                    return new BGDCLBillView
                    {
                        BillType = "MP", CustomerCode = code, MobileNo = mobile, Name = item.Name ?? string.Empty,
                        InstallmentNo = no, InstallmentAmount = installment, SurchargeAmount = item.SurchargeAmount,
                        LastPaymentDate = item.LastPaymentDate, CurrentTotal = total.Value
                    };
                }

                case "DN":
                {
                    var item = RequireItem(await _api.GetDemandNoteAsync(code, mobile, demandNote!, ct));

                    if (!TryParseMoney(item.CurrentTotal, out var total))
                        throw new Exception("BGDCL returned a demand note whose amount cannot be read.");

                    var status = item.Status?.Trim();
                    if (status != null && status.Contains("paid", StringComparison.OrdinalIgnoreCase) && !status.Contains("unpaid", StringComparison.OrdinalIgnoreCase))
                        throw new Exception("This Demand Note is Already Paid.");

                    return new BGDCLBillView
                    {
                        BillType = "DN", CustomerCode = code, MobileNo = mobile, Name = item.Name ?? string.Empty,
                        DemandNoteCode = demandNote, DemandNoteDetails = item.DemandNoteDetails, DemandNoteStatus = status,
                        LastPaymentDate = item.LastDateOfPayment, Category = item.Category, Zone = item.Zone, IsGovt = item.IsGovt,
                        CurrentTotal = total
                    };
                }

                default:
                {
                    var r = await _api.GetNonMeteredBillAsync(code, mobile, ct);

                    if (!r.IsHttpSuccess)
                        throw new Exception(r.Describe());

                    var item = r.Data?.Content?.FirstOrDefault();

                    if (item == null)
                    {
                        // the document answers HTTP 200 with {"Message": "..."} for every refusal
                        if (IsNoDues(r.Message))
                            return new BGDCLBillView { CustomerCode = code, MobileNo = mobile, HasDues = false, CurrentTotal = 0m };

                        throw new Exception(string.IsNullOrWhiteSpace(r.Message) ? "BGDCL returned no bill for this customer." : r.Message);
                    }

                    if (!TryParseMoney(item.CurrentTotal, out var total))
                        throw new Exception("BGDCL returned a bill whose amount cannot be read.");

                    return new BGDCLBillView
                    {
                        CustomerCode = code, MobileNo = mobile, Name = item.Name ?? string.Empty, Category = item.Category, Zone = item.Zone,
                        BillingMonths = item.BillingMonths, SurchargeAmount = item.SurchargeAmount,
                        LastPaymentDate = item.LastPaymentDate, IsGovt = item.IsGovt, CurrentTotal = total
                    };
                }
            }
        }

        private static bool IsNoDues(string? message) =>
            message != null && message.Contains("no dues", StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ duplicate / in-flight guard

        /// <summary>
        /// Why this payment must not be made now (null = it may).
        ///  - a payment of the customer whose outcome is unknown (Pending) blocks everything until it is settled
        ///  - advance (non-metered only): once per customer and day (rule of the old system)
        ///  - cash: the same bill is already Success here (NM: same months and amount, or today when BGDCL gives no months;
        ///    MM: the same bill month and year; MP: the same installment; DN: the same demand note)
        /// </summary>
        private async Task<string?> FindBlockingPaymentAsync(
            BGDCLBillView bill, string payMode, decimal amount, CancellationToken ct, int? exceptChequeId = null)
        {
            var code = bill.CustomerCode;
            var mobile = bill.MobileNo;
            var today = DateTime.Today;

            var pending = await _context.BGDCLTransactions
                .AsNoTracking()
                .Where(x => x.CustomerCode == code && x.CustomerMobile == mobile && x.TxnStatus == StPending)
                .OrderByDescending(x => x.BillCreatedOn)
                .Select(x => new { x.Id, x.BillCreatedOn })
                .FirstOrDefaultAsync(ct);

            if (pending != null)
                return $"A payment of this customer ({pending.BillCreatedOn:dd-MMM-yyyy hh:mm tt}, # {pending.Id}) has no confirmation from BGDCL yet. " +
                       "Find out whether BGDCL booked it before collecting anything again.";

            // a cheque held for the same bill: collect nothing else until it is cleared or cancelled
            if (payMode != "AD")
            {
                IQueryable<BGDCLPendingPayment> heldQuery = _context.BGDCLPendingPayments
                    .AsNoTracking()
                    .Where(x => x.CustomerCode == code && x.CustomerMobile == mobile && x.PendingStatus == "Pending"
                                && (exceptChequeId == null || x.Id != exceptChequeId));

                if (bill.BillType == "MM")
                {
                    var month = bill.BillMonth;
                    var year = bill.BillYear;
                    heldQuery = heldQuery.Where(x => x.BillType == "MM" && x.BillMonth == month && x.BillYear == year);
                }
                else
                {
                    var heldType = bill.BillType;
                    heldQuery = heldQuery.Where(x => x.BillType == heldType);
                }

                var held = await heldQuery.OrderByDescending(x => x.BillCreatedOn)
                    .Select(x => new { x.Id, x.ChequeDetails })
                    .FirstOrDefaultAsync(ct);

                if (held != null)
                    return $"A cheque of this bill is held (# {held.Id}, {held.ChequeDetails}). Clear it or cancel it under Pending Cheques first.";
            }

            if (payMode == "AD")
            {
                var advance = await _context.BGDCLTransactions
                    .AsNoTracking()
                    .AnyAsync(x => x.CustomerCode == code && x.CustomerMobile == mobile && x.PaymentType == "AD"
                                   && x.PaymentDate == today && x.TxnStatus == StSuccess, ct);

                return advance
                    ? "An advance has already been paid today. You can not receive advance more than once in a day."
                    : null;
            }

            IQueryable<BGDCLTransaction> query = _context.BGDCLTransactions
                .AsNoTracking()
                .Where(x => x.CustomerCode == code && x.CustomerMobile == mobile
                            && (x.PaymentType == "CA" || x.PaymentType == "CH" || x.PaymentType == "PO"
                                || x.PaymentType == "CQ" || x.PaymentType == "CC" || x.PaymentType == "PC") && x.TxnStatus == StSuccess);

            string what;

            switch (bill.BillType)
            {
                case "MM":
                {
                    var month = bill.BillMonth;
                    var year = bill.BillYear;
                    query = query.Where(x => x.BillType == "MM" && x.BillMonth == month && x.BillYear == year);
                    what = $"The bill of {month} {year}";
                    break;
                }

                case "MP":
                {
                    var no = bill.InstallmentNo;
                    query = query.Where(x => x.BillType == "MP" && x.InstallmentNo == no);
                    what = $"Installment no. {no}";
                    break;
                }

                case "DN":
                {
                    var dn = bill.DemandNoteCode;
                    query = query.Where(x => x.BillType == "DN" && x.DNoteCode == dn);
                    what = $"The demand note {dn}";
                    break;
                }

                default:
                {
                    var months = bill.BillingMonths;
                    var hasMonths = !string.IsNullOrWhiteSpace(months);

                    query = query.Where(x => x.BillType == "NM" && x.TotalCollection == amount);

                    // The document does not say WHICH months a non-metered bill is for, and the amount is the same every month.
                    // Without the months only a payment of TODAY counts as a duplicate; otherwise next month's bill would be refused.
                    query = hasMonths
                        ? query.Where(x => x.BillingMonths == months)
                        : query.Where(x => x.PaymentDate == today);

                    what = hasMonths ? $"This bill ({months})" : "A bill of this amount for this customer";
                    break;
                }
            }

            var paid = await query
                .OrderByDescending(x => x.BillCreatedOn)
                .Select(x => new { x.Id, x.TransactionID, x.BillCreatedOn })
                .FirstOrDefaultAsync(ct);

            return paid == null
                ? null
                : $"{what} is already paid in this system (Transaction ID {paid.TransactionID}, " +
                  $"{paid.BillCreatedOn:dd-MMM-yyyy hh:mm tt}). Do not collect it again.";
        }

        // ------------------------------------------------------------------ 2. payment

        public Task<BGDCLPayResult> PayNonMeteredAsync(
            int branchId, string customerCode, string mobileNo, string payMode, decimal confirmTotal, string? username,
            CancellationToken cancellationToken = default) =>
            PayBillAsync(branchId, "NM", customerCode, mobileNo, null, payMode, confirmTotal, username, cancellationToken);

        public async Task<BGDCLPayResult> PayBillAsync(
            int branchId, string billType, string customerCode, string mobileNo, string? demandNoteCode,
            string payMode, decimal confirmTotal, string? username,
            CancellationToken cancellationToken = default,
            BGDCLPaymentExtras? extras = null)
        {
            var type = NormalizeType(billType);
            var (code, mobile) = ValidateCustomer(customerCode, mobileNo);
            var demandNote = type == "DN" ? demandNoteCode?.Trim() : null;
            var withTax = payMode == "CH" || payMode == "PO";

            if (payMode != "CA" && !(payMode == "AD" && type == "NM") && !(withTax && type == "MM"))
                throw new Exception("Please select a pay mode.");

            if (confirmTotal <= 0)
                throw new Exception("The amount must be greater than zero.");

            var key = BillKey(branchId, username, type, code, mobile, demandNote);

            if (!_cache.TryGetValue(key, out BGDCLBillView? bill) || bill == null)
                throw new Exception("The bill session has expired. Please get the bill details again.");

            if (!bill.HasDues && payMode == "CA")
                throw new Exception("This customer has no dues: only an advance payment can be received.");

            // the amount of a cash payment is the bill's, not what the browser sends
            if (payMode == "CA" && confirmTotal != bill.CurrentTotal)
                throw new Exception("Please correct Confirm amount. Bill amount and Confirm amount is not same.");

            // chalan / pay order: the cash and the source tax (AIT) together are the bill
            var ait = 0m;
            if (withTax)
            {
                ait = ValidateTaxPayment(payMode, bill.CurrentTotal, confirmTotal, extras);
            }

            var blocked = await FindBlockingPaymentAsync(bill, payMode, confirmTotal, cancellationToken);
            if (blocked != null)
                throw new Exception(blocked);

            var branch = await _context.Branches
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == branchId, cancellationToken)
                ?? throw new Exception("Branch information could not be found.");

            var bank = _options.BankName;
            var label = BGDCLRequestBuilder.BranchLabel(branch.BranchCode, branch.Name);

            string url;
            Action<BGDCLTransaction> fill;

            switch (type)
            {
                case "MM":
                {
                    var input = new BGDCLMeteredPayInput
                    {
                        Bank = bank, BranchLabel = label, CustomerCode = code, Mobile = mobile,
                        BillYear = bill.BillYear ?? string.Empty, BillMonth = bill.BillMonth ?? string.Empty, Amount = confirmTotal
                    };

                    if (withTax)
                    {
                        input.AitAmount = ait;
                        input.ChalanNo = extras!.ChalanNo?.Trim();
                        input.ChalanDate = extras.ChalanDate;
                        input.ChalanBank = extras.ChalanBank?.Trim();
                        input.ChalanBranch = extras.ChalanBranch?.Trim();
                        input.PayOrderNo = extras.PayOrderNo?.Trim();
                        input.PayOrderDate = extras.PayOrderDate;
                        input.PayOrderBank = extras.PayOrderBank?.Trim();
                        input.PayOrderBranch = extras.PayOrderBranch?.Trim();
                        input.PayOrderAuthDate = extras.PayOrderAuthDate;
                    }

                    url = BGDCLRequestBuilder.MeteredPay(
                        payMode == "CH" ? BGDCLMeteredPayMode.Chalan : payMode == "PO" ? BGDCLMeteredPayMode.PayOrder : BGDCLMeteredPayMode.Cash,
                        input);

                    fill = r =>
                    {
                        r.BillMonth = TrimOrNull(bill.BillMonth, 15);
                        r.BillYear = TrimOrNull(bill.BillYear, 4);
                        r.GasBill = bill.GasBill;
                        r.MeteredCharge = bill.MeterCharge;

                        if (!withTax) return;

                        r.AITAmount = ait;

                        if (payMode == "CH")
                        {
                            r.ChalanNo = Trim(input.ChalanNo, 50);
                            r.ChalanDate = BGDCLRequestBuilder.Date(input.ChalanDate);
                            r.ChalanBank = Trim(input.ChalanBank, 200);
                            r.ChalanBranch = Trim(input.ChalanBranch, 200);
                        }
                        else
                        {
                            r.PayOrderNo = Trim(input.PayOrderNo, 50);
                            r.PayOrderDate = BGDCLRequestBuilder.Date(input.PayOrderDate);
                            r.PayOrderBank = Trim(input.PayOrderBank, 200);
                            r.PayOrderBranch = Trim(input.PayOrderBranch, 200);
                            r.PayOrderAuthDate = BGDCLRequestBuilder.Date(input.PayOrderAuthDate);
                        }
                    };
                    break;
                }

                case "MP":
                    // (the old application sends only the branch CODE here)
                    url = BGDCLRequestBuilder.MeteredPartialPay(bank, branch.BranchCode, code, mobile, bill.InstallmentNo ?? 0, confirmTotal);
                    fill = r =>
                    {
                        r.InstallmentNo = bill.InstallmentNo;
                        r.InstallmentAmount = bill.InstallmentAmount;
                    };
                    break;

                case "DN":
                    url = BGDCLRequestBuilder.DemandNotePay(bank, branch.BranchCode, code, mobile, bill.DemandNoteCode ?? string.Empty, confirmTotal);
                    fill = r =>
                    {
                        r.DNoteCode = TrimOrNull(bill.DemandNoteCode, 100);
                        r.DNoteDetails = TrimOrNull(bill.DemandNoteDetails, 100);
                        r.DNoteStatus = TrimOrNull(bill.DemandNoteStatus, 100);
                        r.DNoteLastPaydate = TrimOrNull(bill.LastPaymentDate, 100);
                    };
                    break;

                default:
                    url = payMode == "AD"
                        ? BGDCLRequestBuilder.Advance(code, mobile, confirmTotal, bank, label)
                        : BGDCLRequestBuilder.NonMeteredPay(bank, label, code, mobile, confirmTotal);
                    fill = _ => { };
                    break;
            }

            // the same bill must not be paid twice from one query; it is used up only now, when the request is valid
            // (a refused entry, for example a '/' in a bank name, lets the teller correct it without asking again)
            _cache.Remove(key);

            return await ExecutePaymentAsync(branch, bill, type, payMode, confirmTotal, ait, url, fill, username, cancellationToken);
        }

        /// <summary>
        /// Chalan / pay order: the bank receives the CASH, the customer has paid the source tax (AIT) separately and the bank
        /// has the document of it. Returns the AIT after checking everything BGDCL's document calls required.
        /// </summary>
        private static decimal ValidateTaxPayment(string payMode, decimal billTotal, decimal cash, BGDCLPaymentExtras? e)
        {
            if (e == null) throw new Exception("The source tax (AIT) details are required.");

            var ait = e.AitAmount ?? 0m;

            if (ait <= 0 || ait >= billTotal)
                throw new Exception("AIT amount must be more than zero and less than the bill amount.");

            if (cash + ait != billTotal)
                throw new Exception($"Cash plus AIT must be the bill amount: Tk {billTotal:0.##} - AIT Tk {ait:0.##} = Tk {billTotal - ait:0.##} in cash.");

            static string Need(string? value, string label, int max)
            {
                var v = value?.Trim();
                if (string.IsNullOrEmpty(v)) throw new Exception($"{label} is required.");
                if (v.Length > max) throw new Exception($"{label} is too long (at most {max} characters).");
                return v;
            }

            static DateTime NeedDate(DateTime? value, string label)
            {
                if (value == null) throw new Exception($"{label} is required.");
                if (value.Value.Date > DateTime.Today) throw new Exception($"{label} must not be a future date.");
                return value.Value.Date;
            }

            if (payMode == "CH")
            {
                Need(e.ChalanNo, "Chalan no", 50);
                NeedDate(e.ChalanDate, "Chalan date");
                Need(e.ChalanBank, "Chalan bank", 200);
                Need(e.ChalanBranch, "Chalan branch", 200);
            }
            else
            {
                Need(e.PayOrderNo, "Pay order no", 50);
                var date = NeedDate(e.PayOrderDate, "Pay order date");
                Need(e.PayOrderBank, "Pay order bank", 200);
                Need(e.PayOrderBranch, "Pay order branch", 200);
                var authorized = NeedDate(e.PayOrderAuthDate, "Pay order authorized date");

                if (authorized < date)
                    throw new Exception("The pay order authorized date can not be before the pay order date.");
            }

            return ait;
        }

        // ------------------------------------------------------------------ cheques (held until they clear)

        /// <summary>
        /// BGDCL's document (3.5 - 3.7): bpoPayDetails = "bpoNo_bpoBankName_bpoBranchName" (its examples: 45987456_Sonali_Jatrabari).
        /// The document's text for the non-metered cheque (2.3) says branch before bank, but its example is the same as the metered one:
        /// the order is kept in this one place. An underscore inside a name would split the value, so it becomes a dash.
        /// </summary>
        private static string ChequeDetailsText(BGDCLPaymentExtras e)
        {
            static string P(string? v) => (v ?? string.Empty).Trim().Replace('_', '-');
            return $"{P(e.ChequeNo)}_{P(e.ChequeBank)}_{P(e.ChequeBranch)}";
        }

        private static DateTime? ParseStoredDate(string? text) =>
            DateTime.TryParseExact(text, "dd-MM-yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        /// <summary>The cheque itself: number, branch, bank (BGDCL's format "chequeNumber_BankName_BranchName") and the day it was handed in.</summary>
        private static void ValidateCheque(BGDCLPaymentExtras e)
        {
            if (string.IsNullOrWhiteSpace(e.ChequeNo)) throw new Exception("Cheque number is required.");
            if (string.IsNullOrWhiteSpace(e.ChequeBranch)) throw new Exception("Cheque branch is required.");
            if (string.IsNullOrWhiteSpace(e.ChequeBank)) throw new Exception("Cheque bank is required.");
            if (e.ChequeDate == null) throw new Exception("Cheque date is required (the day the customer handed it in).");
            if (e.ChequeDate.Value.Date > DateTime.Today) throw new Exception("Cheque date must not be a future date.");

            var details = ChequeDetailsText(e);
            if (details.Length > 200) throw new Exception("The cheque details are too long.");

            // refuses a '/' (it would shift the URL parameters)
            BGDCLRequestBuilder.Segment(details, "Cheque details");
        }

        /// <summary>The request of a held cheque, built from what is stored (the amount is the one of the cheque date).</summary>
        private (string Url, Action<BGDCLTransaction> Fill) BuildChequeRequest(BGDCLPendingPayment p, string branchLabel)
        {
            var bank = _options.BankName;
            var chequeDate = ParseStoredDate(p.ChequePaydate) ?? DateTime.Today;
            var details = p.ChequeDetails ?? string.Empty;

            string url;

            if (p.BillType == "NM")
            {
                url = BGDCLRequestBuilder.NonMeteredPayByCheque(bank, branchLabel, p.CustomerCode, p.CustomerMobile, p.TotalCollection, chequeDate, details);
            }
            else
            {
                var input = new BGDCLMeteredPayInput
                {
                    Bank = bank, BranchLabel = branchLabel, CustomerCode = p.CustomerCode, Mobile = p.CustomerMobile,
                    BillYear = p.BillYear ?? string.Empty, BillMonth = p.BillMonth ?? string.Empty, Amount = p.TotalCollection,
                    ChequeDate = chequeDate, ChequeDetails = details
                };

                if (p.PaymentType == "CC" || p.PaymentType == "PC")
                {
                    input.AitAmount = p.AITAmount;
                    input.ChalanNo = p.ChalanNo;
                    input.ChalanDate = ParseStoredDate(p.ChalanDate);
                    input.ChalanBank = p.ChalanBank;
                    input.ChalanBranch = p.ChalanBranch;
                    input.PayOrderNo = p.PayOrderNo;
                    input.PayOrderDate = ParseStoredDate(p.PayOrderDate);
                    input.PayOrderBank = p.PayOrderBank;
                    input.PayOrderBranch = p.PayOrderBranch;
                    input.PayOrderAuthDate = ParseStoredDate(p.PayOrderAuthDate);
                }

                url = BGDCLRequestBuilder.MeteredPay(
                    p.PaymentType == "CC" ? BGDCLMeteredPayMode.ChequeChalan : p.PaymentType == "PC" ? BGDCLMeteredPayMode.ChequePayOrder : BGDCLMeteredPayMode.Cheque,
                    input);
            }

            void Fill(BGDCLTransaction r)
            {
                r.ChequeDetails = TrimOrNull(p.ChequeDetails, 200);
                r.ChequePaydate = TrimOrNull(p.ChequePaydate, 10);
                r.BillMonth = TrimOrNull(p.BillMonth, 15);
                r.BillYear = TrimOrNull(p.BillYear, 4);
                r.GasBill = p.GasBill;
                r.MeteredCharge = p.MeteredCharge;
                r.AITAmount = p.AITAmount;
                r.ChalanNo = TrimOrNull(p.ChalanNo, 50);
                r.ChalanDate = TrimOrNull(p.ChalanDate, 10);
                r.ChalanBank = TrimOrNull(p.ChalanBank, 200);
                r.ChalanBranch = TrimOrNull(p.ChalanBranch, 200);
                r.PayOrderNo = TrimOrNull(p.PayOrderNo, 50);
                r.PayOrderDate = TrimOrNull(p.PayOrderDate, 10);
                r.PayOrderBank = TrimOrNull(p.PayOrderBank, 200);
                r.PayOrderBranch = TrimOrNull(p.PayOrderBranch, 200);
                r.PayOrderAuthDate = TrimOrNull(p.PayOrderAuthDate, 10);
            }

            return (url, Fill);
        }

        public async Task<BGDCLChequeResult> ReceiveChequeAsync(
            int branchId, string billType, string customerCode, string mobileNo, string payMode, decimal confirmTotal,
            string? username, BGDCLPaymentExtras extras, CancellationToken cancellationToken = default)
        {
            var type = NormalizeType(billType);
            var (code, mobile) = ValidateCustomer(customerCode, mobileNo);

            // document: a cheque can pay a non-metered bill (CQ) or a metered one (CQ, CC, PC); installments and demand notes have no cheque API
            var allowed = (type == "NM" && payMode == "CQ") || (type == "MM" && (payMode == "CQ" || payMode == "CC" || payMode == "PC"));
            if (!allowed)
                throw new Exception("Please select a pay mode.");

            if (confirmTotal <= 0)
                throw new Exception("The amount must be greater than zero.");

            var key = BillKey(branchId, username, type, code, mobile, null);

            if (!_cache.TryGetValue(key, out BGDCLBillView? bill) || bill == null)
                throw new Exception("The bill session has expired. Please get the bill details again.");

            if (!bill.HasDues)
                throw new Exception("This customer has no dues: only an advance payment can be received.");

            ValidateCheque(extras);

            // the amount of the cheque is the bill's (as of the cheque date); with a chalan / pay order it is the cash and the tax together
            var ait = 0m;
            if (payMode == "CQ")
            {
                if (confirmTotal != bill.CurrentTotal)
                    throw new Exception("Please correct Confirm amount. Bill amount and Confirm amount is not same.");
            }
            else
            {
                ait = ValidateTaxPayment(payMode == "CC" ? "CH" : "PO", bill.CurrentTotal, confirmTotal, extras);
            }

            var blocked = await FindBlockingPaymentAsync(bill, payMode, confirmTotal, cancellationToken);
            if (blocked != null)
                throw new Exception(blocked);

            var branch = await _context.Branches
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == branchId, cancellationToken)
                ?? throw new Exception("Branch information could not be found.");

            var held = new BGDCLPendingPayment
            {
                BranchId = branchId,
                BranchCode = branch.BranchCode,
                BankName = Trim(_options.BankName, 100),
                CustomerCode = code,
                CustomerMobile = mobile,
                CustomerName = Trim(bill.Name, 100),
                TotalCollection = confirmTotal,
                BillType = type,
                PaymentType = payMode,
                ChequeDetails = ChequeDetailsText(extras),
                ChequePaydate = BGDCLRequestBuilder.Date(extras.ChequeDate),
                LastPaymentDate = TrimOrNull(bill.LastPaymentDate, 15),
                BillMonth = TrimOrNull(bill.BillMonth, 15),
                BillYear = TrimOrNull(bill.BillYear, 4),
                BillCreatedOn = DateTime.Now,
                BillCreatedBy = Trim(username, 20),
                IsGovt = TrimOrNull(bill.IsGovt, 10),
                SurCharge = TryParseMoney(bill.SurchargeAmount, out var sc) ? sc : null,
                GasBill = bill.GasBill,
                MeteredCharge = bill.MeterCharge,
                AITAmount = payMode == "CQ" ? null : ait,
                Category = TrimOrNull(bill.Category, 100),
                Zone = TrimOrNull(bill.Zone, 100),
                BillingMonths = TrimOrNull(bill.BillingMonths, 100),
                PendingStatus = "Pending"
            };

            if (payMode == "CC")
            {
                held.ChalanNo = extras.ChalanNo?.Trim();
                held.ChalanDate = BGDCLRequestBuilder.Date(extras.ChalanDate);
                held.ChalanBank = extras.ChalanBank?.Trim();
                held.ChalanBranch = extras.ChalanBranch?.Trim();
            }
            else if (payMode == "PC")
            {
                held.PayOrderNo = extras.PayOrderNo?.Trim();
                held.PayOrderDate = BGDCLRequestBuilder.Date(extras.PayOrderDate);
                held.PayOrderBank = extras.PayOrderBank?.Trim();
                held.PayOrderBranch = extras.PayOrderBranch?.Trim();
                held.PayOrderAuthDate = BGDCLRequestBuilder.Date(extras.PayOrderAuthDate);
            }

            // the request is built now only to be sure it is valid (a '/' in a name, ...): it is built again when the cheque clears
            held.RequestURL = Trim(BuildChequeRequest(held, BGDCLRequestBuilder.BranchLabel(branch.BranchCode, branch.Name)).Url, 500);

            _context.BGDCLPendingPayments.Add(held);
            _cache.Remove(key);
            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "BGDCL cheque held. Branch: {Branch}, Customer: {Customer}, Type: {Type}, Mode: {Mode}, Amount: {Amount}, Cheque: {Cheque}",
                branch.BranchCode, code, type, payMode, confirmTotal, held.ChequeDetails);

            return new BGDCLChequeResult
            {
                ChequeId = held.Id,
                Message = $"Cheque received and held (# {held.Id}). Nothing was sent to BGDCL: when the cheque has cleared, open Pending Cheques and press 'Cheque cleared'."
            };
        }

        public async Task<BGDCLPayResult> ClearChequeAsync(
            int branchId, int chequeId, string? username, CancellationToken cancellationToken = default)
        {
            var held = await _context.BGDCLPendingPayments
                .FirstOrDefaultAsync(x => x.Id == chequeId && x.BranchId == branchId, cancellationToken)
                ?? throw new Exception("The cheque could not be found.");

            if (held.PendingStatus != "Pending")
                throw new Exception($"This cheque is already {held.PendingStatus}.");

            var branch = await _context.Branches
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == branchId, cancellationToken)
                ?? throw new Exception("Branch information could not be found.");

            // what the screen showed when the cheque was taken (the surcharge, the month, ...)
            var bill = new BGDCLBillView
            {
                BillType = held.BillType, CustomerCode = held.CustomerCode, MobileNo = held.CustomerMobile, Name = held.CustomerName,
                LastPaymentDate = held.LastPaymentDate, IsGovt = held.IsGovt, Category = held.Category, Zone = held.Zone,
                BillingMonths = held.BillingMonths, BillMonth = held.BillMonth, BillYear = held.BillYear,
                GasBill = held.GasBill, MeterCharge = held.MeteredCharge,
                SurchargeAmount = held.SurCharge?.ToString("0.##", CultureInfo.InvariantCulture),
                CurrentTotal = held.TotalCollection + (held.AITAmount ?? 0m)
            };

            // the same safeguards as every payment: nothing unknown pending, the bill not already paid here
            var blocked = await FindBlockingPaymentAsync(bill, held.PaymentType, held.TotalCollection, cancellationToken, held.Id);
            if (blocked != null)
                throw new Exception(blocked);

            var (url, fill) = BuildChequeRequest(held, BGDCLRequestBuilder.BranchLabel(branch.BranchCode, branch.Name));

            var result = await ExecutePaymentAsync(branch, bill, held.BillType, held.PaymentType, held.TotalCollection, held.AITAmount ?? 0m,
                url, fill, username, cancellationToken);

            // BGDCL refused: the cheque stays held (the teller reads why and can retry or cancel it).
            // Success, or no answer (then a Pending payment exists and is settled with 'Check with BGDCL'): the cheque is done.
            if (result.Outcome != BGDCLPayOutcome.Failed)
            {
                held.PendingStatus = "Cleared";
                held.ClearedOn = DateTime.Now;
                held.ClearedBy = Trim(username, 20);
                held.ClearedTransactionId = result.TransactionRowId;
                await _context.SaveChangesAsync(cancellationToken);
            }

            return result;
        }

        public async Task CancelChequeAsync(
            int branchId, int chequeId, string? username, CancellationToken cancellationToken = default)
        {
            var held = await _context.BGDCLPendingPayments
                .FirstOrDefaultAsync(x => x.Id == chequeId && x.BranchId == branchId, cancellationToken)
                ?? throw new Exception("The cheque could not be found.");

            if (held.PendingStatus != "Pending")
                throw new Exception($"This cheque is already {held.PendingStatus}.");

            held.PendingStatus = "Cancelled";
            held.ClearedOn = DateTime.Now;
            held.ClearedBy = Trim(username, 20);
            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("BGDCL cheque {Id} cancelled by {User}", held.Id, username);
        }

        public async Task<List<BGDCLPendingPayment>> GetChequesAsync(
            int branchId, bool includeSettled, CancellationToken cancellationToken = default)
        {
            IQueryable<BGDCLPendingPayment> query = _context.BGDCLPendingPayments
                .AsNoTracking()
                .Where(x => x.BranchId == branchId);

            if (!includeSettled)
                query = query.Where(x => x.PendingStatus == "Pending");

            return await query.OrderByDescending(x => x.BillCreatedOn).ToListAsync(cancellationToken);
        }

        /// <summary>The part every payment shares: log first, send, understand the answer (or ask BGDCL), save.</summary>
        private async Task<BGDCLPayResult> ExecutePaymentAsync(
            Branch branch, BGDCLBillView bill, string type, string payMode, decimal confirmTotal, decimal ait, string url,
            Action<BGDCLTransaction> fill, string? username, CancellationToken cancellationToken)
        {
            var code = bill.CustomerCode;
            var mobile = bill.MobileNo;
            var bank = _options.BankName;

            // what we are about to do is written BEFORE the call
            var log = new BGDCLTxnLog
            {
                BranchId = branch.Id, BranchCode = branch.BranchCode, CustomerCode = code, CustomerMobile = mobile,
                TotalCollection = confirmTotal, BillType = type, PaymentType = payMode, RequestURL = Trim(url, 500),
                CreatedOn = DateTime.Now, CreatedBy = Trim(username, 20), Outcome = "Sent"
            };
            _context.BGDCLTxnLogs.Add(log);
            await _context.SaveChangesAsync(cancellationToken);

            string status;
            string? txId = null;
            string message;
            DateTime? postTime = null;

            if (_options.UseMock)
            {
                status = StSuccess;
                txId = "MOCK" + DateTime.Now.ToString("yyMMddHHmmssfff");
                message = "Test mode: no call was made to BGDCL.";
            }
            else
            {
                var r = await _api.PayAsync(url, cancellationToken);

                if (r.OutcomeUnknown)
                {
                    // Did BGDCL book it? Ask BGDCL instead of paying again.
                    // BGDCL may record the cash alone or the cash plus the source tax (= the bill): either is ours
                    var recovered = await FindBookedPaymentAsync(code, new[] { confirmTotal, confirmTotal + ait }, cancellationToken);

                    if (recovered != null)
                    {
                        status = StSuccess;
                        txId = recovered;
                        message = "Confirmed by BGDCL's reconcile after no answer to the payment (" + r.Describe() + ").";
                    }
                    else
                    {
                        status = StPending;
                        message = "No confirmation from BGDCL (" + r.Describe() + "), and its reconcile does not show the payment. " +
                                  "It is marked Pending: check with BGDCL before collecting again.";
                    }
                }
                else if (r.IsHttpSuccess)
                {
                    txId = r.Data?.Content?.TxId;

                    if (!string.IsNullOrWhiteSpace(txId))
                    {
                        status = StSuccess;
                        message = r.Message ?? "Success";
                        postTime = BGDCLRequestBuilder.FromEpochMilliseconds(r.Data?.Timestamp);
                    }
                    else
                    {
                        status = StFailed;
                        message = r.Message ?? "BGDCL did not return a transaction id.";
                    }
                }
                else
                {
                    status = StFailed;
                    message = r.Describe();
                }
            }

            var row = new BGDCLTransaction
            {
                BranchId = branch.Id,
                BranchCode = branch.BranchCode,
                BankName = Trim(bank, 100),
                CustomerCode = code,
                CustomerMobile = mobile,
                CustomerName = Trim(bill.Name, 100),
                PaymentDate = DateTime.Today,
                TransactionID = string.IsNullOrWhiteSpace(txId) ? null : Trim(txId, 25),
                TotalCollection = confirmTotal,
                BillType = type,
                PaymentType = payMode,
                LastPaymentDate = TrimOrNull(bill.LastPaymentDate, 15),
                BillCreatedOn = DateTime.Now,
                BillCreatedBy = Trim(username, 20),
                RequestURL = Trim(url, 500),
                TxnStatus = status,
                ResMessage = Trim(message, 400),
                IsGovt = TrimOrNull(bill.IsGovt, 10),
                SurCharge = TryParseMoney(bill.SurchargeAmount, out var sc) ? sc : null,
                Category = TrimOrNull(bill.Category, 100),
                Zone = TrimOrNull(bill.Zone, 100),
                BillingMonths = TrimOrNull(bill.BillingMonths, 100),
                PostDateTime = postTime
            };

            fill(row);

            _context.BGDCLTransactions.Add(row);

            log.Outcome = status == StSuccess ? "Success" : status == StFailed ? "Failed" : "Unknown";
            log.ResponseText = Trim(message, 400);
            log.TransactionID = row.TransactionID;

            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "BGDCL payment {Status}. Branch: {Branch}, Customer: {Customer}, Type: {Type}, Mode: {Mode}, Amount: {Amount}, TransactionId: {TxId}",
                status, branch.BranchCode, code, type, payMode, confirmTotal, row.TransactionID ?? "-");

            return new BGDCLPayResult
            {
                Outcome = status == StSuccess ? BGDCLPayOutcome.Success : status == StFailed ? BGDCLPayOutcome.Failed : BGDCLPayOutcome.Pending,
                TransactionRowId = row.Id,
                TransactionId = row.TransactionID,
                Message = message
            };
        }

        private sealed record BgdclEntry(string Number, decimal? Amount);

        /// <summary>What BGDCL's reconcile (custWise) says: the transactions it has of this customer for TODAY.</summary>
        private sealed record BgdclRecord(bool Reachable, IReadOnlyList<BgdclEntry> Entries, string Detail);

        /// <summary>custWise joins several transactions with commas: "a, b" and "3024, 30225".</summary>
        private static IEnumerable<BgdclEntry> SplitTransactions(string? numbers, string? amounts)
        {
            var ns = (numbers ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var amountParts = (amounts ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            for (var i = 0; i < ns.Length; i++)
            {
                // the old application treats "N/A" as "BGDCL has no such payment"
                if (ns[i].Equals("N/A", StringComparison.OrdinalIgnoreCase)) continue;

                decimal? amount = i < amountParts.Length && TryParseMoney(amountParts[i], out var value) ? value : null;
                yield return new BgdclEntry(ns[i], amount);
            }
        }

        private async Task<BgdclRecord> AskBgdclAsync(string customerCode, CancellationToken ct)
        {
            try
            {
                var rc = await _api.ReconcileByCustomerAsync(customerCode, ct);
                if (!rc.IsHttpSuccess) return new BgdclRecord(false, Array.Empty<BgdclEntry>(), rc.Describe());

                var rows = rc.Data?.Content ?? new List<BGDCLReconcileRow>();

                // {"Message": "Invalid Customer Code."} / "Please Provide Registered Bank Name": BGDCL did not look anything up
                if (rows.Count == 0 && !string.IsNullOrWhiteSpace(rc.Message))
                    return new BgdclRecord(false, Array.Empty<BgdclEntry>(), rc.Message!);

                var entries = rows.SelectMany(r => SplitTransactions(r.TransactionNumber, r.TransactionAmount)).ToList();

                return new BgdclRecord(true, entries, entries.Count == 0 ? "no payment record" : "payment records");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "BGDCL reconcile failed for {Customer}", customerCode);
                return new BgdclRecord(false, Array.Empty<BgdclEntry>(), ex.Message);
            }
        }

        /// <summary>
        /// Proof that BGDCL holds OUR payment: one of its transactions of today has the amount we sent and a number that is not
        /// one of our other payments. Returns that transaction number (null = no proof).
        /// </summary>
        private async Task<string?> FindOurPaymentAsync(BgdclRecord record, IReadOnlyCollection<decimal> amounts, int? exceptRowId, CancellationToken ct)
        {
            if (!record.Reachable) return null;

            var candidates = record.Entries.Where(e => e.Amount != null && amounts.Contains(e.Amount.Value)).Select(e => e.Number).Distinct().ToList();
            if (candidates.Count == 0) return null;

            var known = await _context.BGDCLTransactions
                .Where(x => x.TransactionID != null && candidates.Contains(x.TransactionID) && x.Id != exceptRowId)
                .Select(x => x.TransactionID)
                .ToListAsync(ct);

            return candidates.FirstOrDefault(c => !known.Contains(c));
        }

        private async Task<string?> FindBookedPaymentAsync(string customerCode, IReadOnlyCollection<decimal> amounts, CancellationToken ct)
        {
            var record = await AskBgdclAsync(customerCode, ct);
            return await FindOurPaymentAsync(record, amounts, null, ct);
        }

        // ------------------------------------------------------------------ settling a Pending payment

        public async Task<BGDCLResolveResult> ResolvePendingAsync(
            int branchId, int transactionRowId, bool markFailedIfNotBooked, string? username,
            CancellationToken cancellationToken = default)
        {
            var tx = await _context.BGDCLTransactions
                .FirstOrDefaultAsync(x => x.Id == transactionRowId && x.BranchId == branchId, cancellationToken)
                ?? throw new Exception("The payment could not be found.");

            if (tx.TxnStatus != StPending)
                throw new Exception("Only a Pending payment can be checked.");

            if (_options.UseMock)
                throw new Exception("Test mode: BGDCL's reconcile is not connected.");

            // BGDCL's customer-wise reconcile shows the CURRENT day only (document v01, 5.2)
            if (tx.PaymentDate.Date != DateTime.Today)
                return new BGDCLResolveResult
                {
                    Outcome = BGDCLResolveOutcome.CannotVerify,
                    Message = $"BGDCL's customer reconcile covers the current day only, and this payment was made on {tx.PaymentDate:dd-MMM-yyyy}, " +
                              "so it cannot be verified here. Ask BGDCL (customer code, amount, date) whether it holds this payment, then ask Head Office to settle it. Nothing was changed."
                };

            var record = await AskBgdclAsync(tx.CustomerCode, cancellationToken);

            // BGDCL could not be asked: never decide without it
            if (!record.Reachable)
                return new BGDCLResolveResult
                {
                    Outcome = BGDCLResolveOutcome.Unreachable,
                    Message = $"BGDCL could not be asked now ({record.Detail}). Nothing was changed. Try again later."
                };

            var amounts = new[] { tx.TotalCollection, tx.TotalCollection + (tx.AITAmount ?? 0m) }.Distinct().ToList();
            var number = await FindOurPaymentAsync(record, amounts, tx.Id, cancellationToken);

            if (number != null)
            {
                tx.TxnStatus = StSuccess;
                tx.TransactionID = Trim(number, 25);
                tx.ResMessage = Trim($"Confirmed by BGDCL's reconcile (checked by {username} on {DateTime.Now:dd-MMM-yyyy hh:mm tt}).", 400);

                await CloseLogAsync(tx, "Success", tx.ResMessage, tx.TransactionID, cancellationToken);
                await _context.SaveChangesAsync(cancellationToken);

                _logger.LogInformation("BGDCL pending payment {Id} confirmed by reconcile: {TxId}", tx.Id, tx.TransactionID);

                return new BGDCLResolveResult
                {
                    Outcome = BGDCLResolveOutcome.Confirmed,
                    Message = $"BGDCL has this payment. It is now Success (Transaction ID {tx.TransactionID})."
                };
            }

            var what = record.Entries.Count == 0
                ? "BGDCL has no payment record of this customer for today"
                : "BGDCL's records of this customer for today are other payments (" +
                  string.Join("; ", record.Entries.Take(3).Select(e => $"{e.Number}: Tk {(e.Amount.HasValue ? e.Amount.Value.ToString("N2") : "?")}")) + ")";

            if (!markFailedIfNotBooked)
                return new BGDCLResolveResult
                {
                    Outcome = BGDCLResolveOutcome.NotBooked,
                    Message = what + ", so this payment is NOT confirmed. If you are sure BGDCL did not take it, use 'Mark Failed'; the customer can then be collected again."
                };

            tx.TxnStatus = StFailed;
            tx.ResMessage = Trim($"Marked Failed by {username} on {DateTime.Now:dd-MMM-yyyy hh:mm tt}: {what}.", 400);

            await CloseLogAsync(tx, "Failed", tx.ResMessage, null, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation("BGDCL pending payment {Id} marked Failed by {User}: {What}", tx.Id, username, what);

            return new BGDCLResolveResult
            {
                Outcome = BGDCLResolveOutcome.MarkedFailed,
                Message = "Marked as Failed: " + what + ". The customer can be collected again."
            };
        }

        /// <summary>The log row written before the call said "Unknown"; it now gets the final outcome.</summary>
        private async Task CloseLogAsync(BGDCLTransaction tx, string outcome, string? text, string? transactionId, CancellationToken ct)
        {
            var url = tx.RequestURL;

            var log = await _context.BGDCLTxnLogs
                .Where(x => x.BranchId == tx.BranchId && x.CustomerCode == tx.CustomerCode && x.RequestURL == url && x.Outcome == "Unknown")
                .OrderByDescending(x => x.Id)
                .FirstOrDefaultAsync(ct);

            if (log == null) return;

            log.Outcome = outcome;
            log.ResponseText = Trim(text, 400);
            log.TransactionID = transactionId;
        }

        public async Task<List<BGDCLTransaction>> GetPendingListAsync(
            int branchId, CancellationToken cancellationToken = default)
        {
            return await _context.BGDCLTransactions
                .AsNoTracking()
                .Where(x => x.BranchId == branchId && x.TxnStatus == StPending)
                .OrderByDescending(x => x.BillCreatedOn)
                .ToListAsync(cancellationToken);
        }

        // ------------------------------------------------------------------ lists

        public async Task<List<BGDCLTransaction>> GetCollectionListAsync(
            int branchId, DateTime date, CancellationToken cancellationToken = default)
        {
            var day = date.Date;
            var next = day.AddDays(1);

            return await _context.BGDCLTransactions
                .AsNoTracking()
                .Where(x => x.BranchId == branchId && x.BillCreatedOn >= day && x.BillCreatedOn < next)
                .OrderByDescending(x => x.BillCreatedOn)
                .ToListAsync(cancellationToken);
        }

        public async Task<BGDCLTransaction?> GetTransactionAsync(
            int branchId, int transactionRowId, CancellationToken cancellationToken = default)
        {
            return await _context.BGDCLTransactions
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == transactionRowId && x.BranchId == branchId, cancellationToken);
        }
    }
}
