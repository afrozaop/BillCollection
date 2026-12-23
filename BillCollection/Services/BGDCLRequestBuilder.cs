using System.Globalization;
using BillCollection.Models.BGDCL;

namespace BillCollection.Services
{
    /// <summary>
    /// Builds the relative URLs of the BGDCL API. The API takes everything in the URL path, so every value is
    /// checked and escaped here; the formats are those of the old BGDCL application (verified against its stored RequestURLs).
    /// </summary>
    public static class BGDCLRequestBuilder
    {
        private static readonly string[] MonthNames =
        {
            "JANUARY", "FEBRUARY", "MARCH", "APRIL", "MAY", "JUNE",
            "JULY", "AUGUST", "SEPTEMBER", "OCTOBER", "NOVEMBER", "DECEMBER"
        };

        private static readonly string[] AllowedPayPrefixes =
        {
            "nmBillPay/", "nmBillPayByCheque/", "advancePayment/",
            "meteredCustomer/billPay/", "meteredCustomer/billPayByCheque/",
            "meteredPartial/billPay/", "payDemandNote/"
        };

        /// <summary>
        /// One URL segment. A slash would silently split the value into two path parameters and shift all the
        /// following ones (the old system had that risk), so it is refused. Optional values may be empty (empty segment).
        /// </summary>
        public static string Segment(string? value, string field, bool optional = false)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (optional) return string.Empty;
                throw new ArgumentException($"{field} is required.");
            }

            var v = value.Trim();

            if (v.Length > 200) throw new ArgumentException($"{field} is too long.");
            if (v.Contains('/') || v.Contains('\\')) throw new ArgumentException($"{field} must not contain '/' or '\\'.");
            if (v.Any(char.IsControl)) throw new ArgumentException($"{field} contains an invalid character.");

            return Uri.EscapeDataString(v);
        }

        public static string Amount(decimal amount)
        {
            if (amount <= 0) throw new ArgumentException("The amount must be greater than zero.");
            return amount.ToString("0.##", CultureInfo.InvariantCulture);
        }

        public static string Money(decimal? value) =>
            value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : string.Empty;

        public static string Date(DateTime? date) =>
            date.HasValue ? date.Value.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture) : string.Empty;

        /// <summary>"0201-BARISAL" (slashes in a branch name become '-'); only the code when there is no name.</summary>
        public static string BranchLabel(string branchCode, string? branchName)
        {
            var code = Segment(branchCode, "Branch code");
            if (string.IsNullOrWhiteSpace(branchName)) return code;

            var name = branchName.Trim().Replace('/', '-').Replace('\\', '-');
            return Segment(branchCode.Trim() + "-" + name, "Branch");
        }

        /// <summary>"October" (any case) or "10" -> "10".</summary>
        public static string MonthNumber(string? month)
        {
            if (string.IsNullOrWhiteSpace(month)) throw new ArgumentException("Bill month is required.");

            var m = month.Trim();

            if (int.TryParse(m, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n >= 1 && n <= 12)
                return n.ToString(CultureInfo.InvariantCulture);

            var index = Array.IndexOf(MonthNames, m.ToUpperInvariant());
            if (index < 0) throw new ArgumentException($"Unknown bill month '{month}'.");

            return (index + 1).ToString(CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ bill queries (GET)

        public static string NonMeteredBill(string customerCode, string mobile) =>
            $"nmCustCode/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}";

        public static string MeteredBill(string customerCode, string mobile) =>
            $"meteredCustomer/single/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}";

        public static string MeteredPartialBill(string customerCode, string mobile) =>
            $"meteredPartial/single/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}";

        public static string DemandNote(string customerCode, string mobile, string demandNoteCode) =>
            $"demandNote/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}/{Segment(demandNoteCode, "Demand note")}";

        // ------------------------------------------------------------------ payments (POST)

        public static string NonMeteredPay(string bank, string branchLabel, string customerCode, string mobile, decimal amount) =>
            $"nmBillPay/{Segment(bank, "Bank")}/{branchLabel}/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}/{Amount(amount)}";

        public static string Advance(string customerCode, string mobile, decimal amount, string bank, string branchLabel) =>
            $"advancePayment/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}/{Amount(amount)}/{Segment(bank, "Bank")}/{branchLabel}";

        public static string NonMeteredPayByCheque(string bank, string branchLabel, string customerCode, string mobile,
            decimal amount, DateTime chequeDate, string chequeDetails) =>
            $"nmBillPayByCheque/{Segment(bank, "Bank")}/{branchLabel}/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}" +
            $"/{Amount(amount)}/{Date(chequeDate)}/{Segment(chequeDetails, "Cheque details")}";

        public static string MeteredPartialPay(string bank, string branchCode, string customerCode, string mobile, int installmentNo, decimal amount) =>
            // (the old system sends only the branch CODE here, not code-name)
            $"meteredPartial/billPay/{Segment(bank, "Bank")}/{Segment(branchCode, "Branch code")}/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}" +
            $"/{installmentNo.ToString(CultureInfo.InvariantCulture)}/{Amount(amount)}";

        public static string DemandNotePay(string bank, string branchCode, string customerCode, string mobile, string demandNoteCode, decimal amount) =>
            // (code only, like the old system)
            $"payDemandNote/{Segment(bank, "Bank")}/{Segment(branchCode, "Branch code")}/{Segment(customerCode, "Customer code")}/{Segment(mobile, "Mobile no")}" +
            $"/{Segment(demandNoteCode, "Demand note")}/{Amount(amount)}";

        public static string MeteredPay(BGDCLMeteredPayMode mode, BGDCLMeteredPayInput i)
        {
            var head =
                $"{Segment(i.Bank, "Bank")}/{i.BranchLabel}/{Segment(i.CustomerCode, "Customer code")}/{Segment(i.Mobile, "Mobile no")}" +
                $"/{Segment(i.BillYear, "Bill year")}/{MonthNumber(i.BillMonth)}/{Amount(i.Amount)}";

            string chalan() =>
                $"{Money(i.AitAmount)}/{Segment(i.ChalanNo, "Chalan no", true)}/{Date(i.ChalanDate)}" +
                $"/{Segment(i.ChalanBank, "Chalan bank", true)}/{Segment(i.ChalanBranch, "Chalan branch", true)}";

            string payOrder() =>
                $"{Money(i.AitAmount)}/{Segment(i.PayOrderNo, "Pay order no", true)}/{Date(i.PayOrderDate)}" +
                $"/{Segment(i.PayOrderBank, "Pay order bank", true)}/{Segment(i.PayOrderBranch, "Pay order branch", true)}/{Date(i.PayOrderAuthDate)}";

            string cheque() => $"{Date(i.ChequeDate)}/{Segment(i.ChequeDetails, "Cheque details")}";

            return mode switch
            {
                BGDCLMeteredPayMode.Cash => $"meteredCustomer/billPay/single/{head}",
                BGDCLMeteredPayMode.Chalan => $"meteredCustomer/billPay/singleWithChalan/{head}/{chalan()}",
                BGDCLMeteredPayMode.PayOrder => $"meteredCustomer/billPay/singleWithPayorder/{head}/{payOrder()}",
                BGDCLMeteredPayMode.Cheque => $"meteredCustomer/billPayByCheque/single/{head}/{cheque()}",
                BGDCLMeteredPayMode.ChequeChalan => $"meteredCustomer/billPayByCheque/singleWithChalan/{head}/{chalan()}/{cheque()}",
                BGDCLMeteredPayMode.ChequePayOrder => $"meteredCustomer/billPayByCheque/singleWithPayorder/{head}/{payOrder()}/{cheque()}",
                _ => throw new ArgumentException("Unknown payment mode.")
            };
        }

        // ------------------------------------------------------------------ reconcile (GET, reconcile base address)

        // The document (v01): custWise/:custCode/:bankName   and   bankWise/:date/:bankName  (an optional ?branchName=... filter exists; not used).

        public static string ReconcileByCustomer(string customerCode, string bank) =>
            $"custWise/{Segment(customerCode, "Customer code")}/{Segment(bank, "Bank")}";

        public static string ReconcileByBank(DateTime date, string bank) =>
            $"bankWise/{Date(date)}/{Segment(bank, "Bank")}";

        // ------------------------------------------------------------------ guards / helpers

        /// <summary>Only the known payment endpoints may be POSTed (nothing built from outside input is trusted).</summary>
        public static bool IsAllowedPayPath(string? relativeUrl) =>
            !string.IsNullOrWhiteSpace(relativeUrl)
            && !relativeUrl.Contains("://")
            && !relativeUrl.Contains("..")
            && !relativeUrl.StartsWith('/')
            && AllowedPayPrefixes.Any(p => relativeUrl.StartsWith(p, StringComparison.Ordinal));

        /// <summary>BGDCL's "timestamp" is milliseconds since 1970 (as text).</summary>
        public static DateTime? FromEpochMilliseconds(string? value)
        {
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms)) return null;

            return DateTime.SpecifyKind(new DateTime(1970, 1, 1).AddMilliseconds(ms), DateTimeKind.Utc).ToLocalTime();
        }
    }
}
