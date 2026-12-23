using System.Globalization;
using System.Text;
using BillCollection.Models.BGDCL;

namespace BillCollection.Services
{
    /// <summary>CSV files (open in Excel). UTF-8 with a byte order mark so Bangla names show correctly.</summary>
    public static class BGDCLCsv
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Cell(string? value)
        {
            var v = value ?? string.Empty;

            // a cell that starts like a formula would be run by Excel
            if (v.Length > 0 && (v[0] == '=' || v[0] == '+' || v[0] == '-' || v[0] == '@')) v = "'" + v;

            return v.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        private static string Money(decimal? value) => value?.ToString("0.00", Inv) ?? string.Empty;

        private static byte[] Bytes(StringBuilder sb) =>
            Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();

        public static byte[] Transactions(IEnumerable<BGDCLTransaction> items, bool withBranch)
        {
            var sb = new StringBuilder();

            sb.AppendLine((withBranch ? "Branch," : "") +
                "SL,Date,Time,Transaction ID,Customer Code,Customer Name,Mobile,Bill Type,Pay Mode,Amount,AIT,Status,Bill Month/Installment/DN,Cheque / Chalan / Pay Order,Message");

            var sl = 0;
            foreach (var x in items)
            {
                sl++;

                var detail = x.BillType switch
                {
                    "MM" => $"{x.BillMonth} {x.BillYear}".Trim(),
                    "MP" => x.InstallmentNo?.ToString(Inv) ?? string.Empty,
                    "DN" => x.DNoteCode ?? string.Empty,
                    _ => x.BillingMonths ?? string.Empty
                };

                var instrument = !string.IsNullOrEmpty(x.ChequeDetails) ? "Cheque " + x.ChequeDetails
                    : !string.IsNullOrEmpty(x.ChalanNo) ? "Chalan " + x.ChalanNo
                    : !string.IsNullOrEmpty(x.PayOrderNo) ? "Pay Order " + x.PayOrderNo
                    : string.Empty;

                var cells = new[]
                {
                    sl.ToString(Inv),
                    x.BillCreatedOn.ToString("yyyy-MM-dd", Inv),
                    x.BillCreatedOn.ToString("HH:mm:ss", Inv),
                    x.TransactionID ?? string.Empty,
                    x.CustomerCode,
                    x.CustomerName,
                    x.CustomerMobile,
                    x.BillType,
                    x.PaymentType ?? string.Empty,
                    Money(x.TotalCollection),
                    Money(x.AITAmount),
                    x.TxnStatus ?? string.Empty,
                    detail,
                    instrument,
                    x.ResMessage ?? string.Empty
                };

                // mobile numbers are written as ="017..." so Excel keeps the leading zero
                var line = cells.Select(Cell).ToArray();
                line[6] = "=\"" + new string((x.CustomerMobile ?? string.Empty).Where(char.IsDigit).ToArray()) + "\"";

                sb.AppendLine((withBranch ? Cell(x.BranchCode) + "," : "") + string.Join(",", line));
            }

            return Bytes(sb);
        }

        public static byte[] BranchSummary(IEnumerable<BGDCLBranchSummary> items)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Branch Code,Branch Name,No. of Bills,Total Collection,AIT (at source),Rev. Stamp,Pending,Failed");

            foreach (var x in items)
                sb.AppendLine(string.Join(",", new[]
                {
                    Cell(x.BranchCode), Cell(x.BranchName), x.BillCount.ToString(Inv), Money(x.TotalCollection),
                    Money(x.AitAmount), Money(x.RevStamp), x.PendingCount.ToString(Inv), x.FailedCount.ToString(Inv)
                }));

            return Bytes(sb);
        }
    }
}
