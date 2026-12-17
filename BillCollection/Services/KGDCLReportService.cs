using BillCollection.Interfaces;
using BillCollection.Models;
using BillCollection.Models.KGDCL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    public class KGDCLReportService : IKGDCLReportService
    {
        /// <summary>Revenue stamp that is deducted for every collected bill.</summary>
        public const decimal RevStampPerBill = 10m;

        private const string StSuccess = "Success";
        private const string StPending = "Pending";
        private const string StFailed = "Failed";

        private readonly ApplicationDbContext _context;
        private readonly IKGDCLApiClient _api;
        private readonly KGDCLOptions _options;
        private readonly ILogger<KGDCLReportService> _logger;

        public KGDCLReportService(
            ApplicationDbContext context,
            IKGDCLApiClient api,
            IOptions<KGDCLOptions> options,
            ILogger<KGDCLReportService> logger)
        {
            _context = context;
            _api = api;
            _options = options.Value;
            _logger = logger;
        }

        /// <summary>
        /// The KGDCL account a customer's money belongs to, from the letters in front of the dash of the customer code:
        /// DM / NM = Domestic, CM = Commercial, everything else (IN, CN ...) = Industrial.
        /// </summary>
        public static string AccountOf(string? customerCode)
        {
            var code = (customerCode ?? string.Empty).Trim().ToUpperInvariant();
            var dash = code.IndexOf('-');
            var kind = dash >= 2 ? code.Substring(dash - 2, 2) : string.Empty;

            return kind switch
            {
                "DM" or "NM" => "SND 44-KGDCL Domestic",
                "CM" => "SND 46-KGDCL Commercial",
                _ => "SND 45-KGDCL Industrial"
            };
        }

        private static (DateTime from, DateTime toExclusive) Range(DateTime from, DateTime to)
        {
            var a = from.Date;
            var b = to.Date;
            if (b < a) (a, b) = (b, a);
            return (a, b.AddDays(1));
        }

        public async Task<List<KGDCLTransaction>> GetTransactionsAsync(
            int? branchId, DateTime from, DateTime to, string? status, string? billType,
            CancellationToken cancellationToken = default)
        {
            var (start, end) = Range(from, to);

            var query = _context.KGDCLTransactions
                .AsNoTracking()
                .Where(x => x.BillCreatedOn >= start && x.BillCreatedOn < end);

            if (branchId != null) query = query.Where(x => x.BranchId == branchId.Value);
            if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.TxnStatus == status);
            if (!string.IsNullOrWhiteSpace(billType)) query = query.Where(x => x.BillType == billType);

            return await query
                .OrderBy(x => x.BillCreatedOn)
                .ThenBy(x => x.Id)
                .ToListAsync(cancellationToken);
        }

        public async Task<KGDCLDepositReport> GetDepositReportAsync(
            int branchId, DateTime date, CancellationToken cancellationToken = default)
        {
            var day = date.Date;

            var branch = await _context.Branches
                .AsNoTracking()
                .Where(b => b.Id == branchId)
                .Select(b => new { b.BranchCode, b.Name })
                .FirstOrDefaultAsync(cancellationToken);

            var rows = await _context.KGDCLTransactions
                .AsNoTracking()
                .Where(x => x.BranchId == branchId && x.TxnStatus == StSuccess
                            && x.BillCreatedOn >= day && x.BillCreatedOn < day.AddDays(1))
                .Select(x => new { x.CustomerCode, x.TotalCollection })
                .ToListAsync(cancellationToken);

            var report = new KGDCLDepositReport
            {
                Date = day,
                BranchCode = branch?.BranchCode ?? string.Empty,
                BranchName = branch?.Name ?? string.Empty
            };

            report.Lines = rows
                .GroupBy(x => AccountOf(x.CustomerCode))
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new KGDCLDepositLine
                {
                    Account = g.Key,
                    BillCount = g.Count(),
                    TotalCollection = g.Sum(x => x.TotalCollection),
                    RevStamp = g.Count() * RevStampPerBill
                })
                .ToList();

            return report;
        }

        public async Task<List<KGDCLBranchSummary>> GetBranchSummaryAsync(
            DateTime from, DateTime to, CancellationToken cancellationToken = default)
        {
            var (start, end) = Range(from, to);

            var rows = await _context.KGDCLTransactions
                .AsNoTracking()
                .Where(x => x.BillCreatedOn >= start && x.BillCreatedOn < end)
                .Select(x => new { x.BranchId, x.BranchCode, x.TxnStatus, x.TotalCollection, x.AITAmount })
                .ToListAsync(cancellationToken);

            var ids = rows.Select(x => x.BranchId).Distinct().ToList();

            var names = await _context.Branches
                .AsNoTracking()
                .Where(b => ids.Contains(b.Id))
                .Select(b => new { b.Id, b.Name })
                .ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);

            return rows
                .GroupBy(x => new { x.BranchId, x.BranchCode })
                .Select(g =>
                {
                    var ok = g.Where(x => x.TxnStatus == StSuccess).ToList();
                    return new KGDCLBranchSummary
                    {
                        BranchCode = g.Key.BranchCode,
                        BranchName = names.TryGetValue(g.Key.BranchId, out var n) ? n : string.Empty,
                        BillCount = ok.Count,
                        TotalCollection = ok.Sum(x => x.TotalCollection),
                        AitAmount = ok.Sum(x => x.AITAmount ?? 0m),
                        RevStamp = ok.Count * RevStampPerBill,
                        PendingCount = g.Count(x => x.TxnStatus == StPending),
                        FailedCount = g.Count(x => x.TxnStatus == StFailed)
                    };
                })
                .OrderBy(x => x.BranchCode, StringComparer.Ordinal)
                .ToList();
        }

        public async Task<KGDCLReconcileReport> ReconcileAsync(DateTime date, CancellationToken cancellationToken = default)
        {
            var day = date.Date;

            var report = new KGDCLReconcileReport { Date = day, IsMockMode = _options.UseMock };

            report.Branches = await GetBranchSummaryAsync(day, day, cancellationToken);
            report.LocalCount = report.Branches.Sum(x => x.BillCount);
            report.LocalCash = report.Branches.Sum(x => x.TotalCollection);
            report.LocalAit = report.Branches.Sum(x => x.AitAmount);
            report.PendingCount = report.Branches.Sum(x => x.PendingCount);

            if (_options.UseMock)
            {
                report.Message = "TEST MODE: KGDCL was not asked.";
                return report;
            }

            try
            {
                var answer = await _api.ReconcileByBankAsync(day, cancellationToken);

                if (!answer.IsHttpSuccess)
                {
                    report.Message = answer.Describe();
                    return report;
                }

                var row = answer.Data?.Content?.FirstOrDefault();

                // {"Message": "..."} : KGDCL did not give totals (for example before 3 pm, or a day older than 7 days)
                if (row == null || (string.IsNullOrWhiteSpace(row.NoOfTransaction) && string.IsNullOrWhiteSpace(row.SumOfTransaction)))
                {
                    report.Message = string.IsNullOrWhiteSpace(answer.Message) ? "KGDCL gave no totals for this day." : answer.Message;
                    return report;
                }

                if (int.TryParse(row.NoOfTransaction?.Trim(), out var count)) report.KgdclCount = count;
                if (KGDCLService.TryParseMoney(row.SumOfTransaction, out var sum)) report.KgdclAmount = sum;

                report.KgdclAnswered = report.KgdclCount != null && report.KgdclAmount != null;
                if (!report.KgdclAnswered) report.Message = "KGDCL's answer could not be read.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "KGDCL bankWise reconcile failed for {Date}", day);
                report.Message = ex.Message;
            }

            return report;
        }
    }
}
