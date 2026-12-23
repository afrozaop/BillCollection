using BillCollection.Interfaces;
using BillCollection.Models;
using BillCollection.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace BillCollection.Services
{
    public class BranchService : IBranchService
    {
        private readonly ApplicationDbContext _context;

        public BranchService(
            ApplicationDbContext context)
        {
            _context = context;
        }

        public async Task<Branch?> GetBranchAsync(
            int branchId)
        {
            return await _context.Branches
                .AsNoTracking()
                .FirstOrDefaultAsync(x =>
                    x.Id == branchId &&
                    x.IsActive);
        }

        public async Task<List<BranchBillProvider>>
            GetAssignedProvidersAsync(
                int branchId)
        {
            return await _context
                .BranchBillProviders
                .AsNoTracking()
                .Include(x => x.Provider)
                .Where(x =>
                    x.BranchId == branchId &&
                    x.IsActive &&
                    x.Provider.IsActive)
                .OrderBy(x =>
                    x.Provider.ProviderName)
                .ToListAsync();
        }

        // =========================================================
        // DASHBOARD: provider-wise summary
        // =========================================================

        public async Task<BranchDashboardViewModel?>
            GetDashboardAsync(
                int branchId)
        {
            var branch = await GetBranchAsync(branchId);

            if (branch == null)
            {
                return null;
            }

            var assigned = await GetAssignedProvidersAsync(branchId);
            var today = DateTime.Today;

            var model = new BranchDashboardViewModel
            {
                Branch = branch,
                Today = today
            };

            foreach (var item in assigned)
            {
                var code = item.Provider?.ProviderCode ?? string.Empty;
                var kind = KindOf(code, item.Provider?.ProviderName);

                // Only BREB has collection data in this application so far.
                // Add the other providers here when their transactions exist.
                var summary =
                    kind == "BREB"
                        ? await BuildBrebSummaryAsync(branchId, today)
                        : kind == "KGDCL"
                            ? await BuildKgdclSummaryAsync(branchId, today)
                            : kind == "BGDCL"
                                ? await BuildBgdclSummaryAsync(branchId, today)
                                : new ProviderSummaryViewModel();

                summary.Kind = kind;
                summary.ProviderCode = code;
                summary.ProviderName = item.Provider?.ProviderName ?? code;

                model.Providers.Add(summary);
            }

            return model;
        }

        private async Task<ProviderSummaryViewModel>
            BuildBrebSummaryAsync(
                int branchId,
                DateTime today)
        {
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var weekStart = today.AddDays(-6);
            var since = monthStart < weekStart ? monthStart : weekStart;
            var tomorrow = today.AddDays(1);

            // successful collections since the start of the month / last 7 days (a few hundred rows at most)
            var rows = await _context.BREBTransactions
                .AsNoTracking()
                .Where(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Success" &&
                    x.CreatedOn >= since)
                .Select(x => new
                {
                    x.CreatedOn,
                    x.Amount,
                    x.Vat
                })
                .ToListAsync();

            var todayRows = rows.Where(x => x.CreatedOn >= today && x.CreatedOn < tomorrow).ToList();
            var monthRows = rows.Where(x => x.CreatedOn >= monthStart).ToList();

            var pending = await _context.BREBTransactions
                .AsNoTracking()
                .CountAsync(x =>
                    x.BranchId == branchId &&
                    (x.TxnStatus == "WaitingForAcknowledgement" || x.TxnStatus == "Pending"));

            var disputes = await _context.BREBTransactions
                .AsNoTracking()
                .CountAsync(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Dispute");

            var failedToday = await _context.BREBTransactions
                .AsNoTracking()
                .CountAsync(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Failed" &&
                    x.CreatedOn >= today &&
                    x.CreatedOn < tomorrow);

            var summary = new ProviderSummaryViewModel
            {
                HasSummary = true,
                TodayCount = todayRows.Count,
                TodayAmount = todayRows.Sum(x => x.Amount),
                TodayVat = todayRows.Sum(x => x.Vat),
                MonthCount = monthRows.Count,
                MonthAmount = monthRows.Sum(x => x.Amount),
                LastCollectionOn = rows.Count == 0 ? null : rows.Max(x => x.CreatedOn),
                PendingCount = pending,
                DisputeCount = disputes,
                FailedTodayCount = failedToday
            };

            for (var i = 0; i < 7; i++)
            {
                var day = today.AddDays(-i);
                var next = day.AddDays(1);
                var dayRows = rows.Where(x => x.CreatedOn >= day && x.CreatedOn < next).ToList();

                summary.Last7Days.Add(new ProviderDaySummary
                {
                    Date = day,
                    Count = dayRows.Count,
                    Amount = dayRows.Sum(x => x.Amount)
                });
            }

            return summary;
        }


        private async Task<ProviderSummaryViewModel>
            BuildKgdclSummaryAsync(
                int branchId,
                DateTime today)
        {
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var weekStart = today.AddDays(-6);
            var since = monthStart < weekStart ? monthStart : weekStart;
            var tomorrow = today.AddDays(1);

            var rows = await _context.KGDCLTransactions
                .AsNoTracking()
                .Where(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Success" &&
                    x.BillCreatedOn >= since)
                .Select(x => new
                {
                    x.BillCreatedOn,
                    x.TotalCollection
                })
                .ToListAsync();

            var todayRows = rows.Where(x => x.BillCreatedOn >= today && x.BillCreatedOn < tomorrow).ToList();
            var monthRows = rows.Where(x => x.BillCreatedOn >= monthStart).ToList();

            var pending = await _context.KGDCLTransactions
                .AsNoTracking()
                .CountAsync(x => x.BranchId == branchId && x.TxnStatus == "Pending");

            var failedToday = await _context.KGDCLTransactions
                .AsNoTracking()
                .CountAsync(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Failed" &&
                    x.BillCreatedOn >= today &&
                    x.BillCreatedOn < tomorrow);

            var summary = new ProviderSummaryViewModel
            {
                HasSummary = true,
                TodayCount = todayRows.Count,
                TodayAmount = todayRows.Sum(x => x.TotalCollection),
                MonthCount = monthRows.Count,
                MonthAmount = monthRows.Sum(x => x.TotalCollection),
                LastCollectionOn = rows.Count == 0 ? null : rows.Max(x => x.BillCreatedOn),
                PendingCount = pending,
                DisputeCount = 0,
                FailedTodayCount = failedToday
            };

            for (var i = 0; i < 7; i++)
            {
                var day = today.AddDays(-i);
                var next = day.AddDays(1);
                var dayRows = rows.Where(x => x.BillCreatedOn >= day && x.BillCreatedOn < next).ToList();

                summary.Last7Days.Add(new ProviderDaySummary
                {
                    Date = day,
                    Count = dayRows.Count,
                    Amount = dayRows.Sum(x => x.TotalCollection)
                });
            }

            return summary;
        }


        private async Task<ProviderSummaryViewModel>
            BuildBgdclSummaryAsync(
                int branchId,
                DateTime today)
        {
            var monthStart = new DateTime(today.Year, today.Month, 1);
            var weekStart = today.AddDays(-6);
            var since = monthStart < weekStart ? monthStart : weekStart;
            var tomorrow = today.AddDays(1);

            var rows = await _context.BGDCLTransactions
                .AsNoTracking()
                .Where(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Success" &&
                    x.BillCreatedOn >= since)
                .Select(x => new
                {
                    x.BillCreatedOn,
                    x.TotalCollection
                })
                .ToListAsync();

            var todayRows = rows.Where(x => x.BillCreatedOn >= today && x.BillCreatedOn < tomorrow).ToList();
            var monthRows = rows.Where(x => x.BillCreatedOn >= monthStart).ToList();

            var pending = await _context.BGDCLTransactions
                .AsNoTracking()
                .CountAsync(x => x.BranchId == branchId && x.TxnStatus == "Pending");

            var failedToday = await _context.BGDCLTransactions
                .AsNoTracking()
                .CountAsync(x =>
                    x.BranchId == branchId &&
                    x.TxnStatus == "Failed" &&
                    x.BillCreatedOn >= today &&
                    x.BillCreatedOn < tomorrow);

            var summary = new ProviderSummaryViewModel
            {
                HasSummary = true,
                TodayCount = todayRows.Count,
                TodayAmount = todayRows.Sum(x => x.TotalCollection),
                MonthCount = monthRows.Count,
                MonthAmount = monthRows.Sum(x => x.TotalCollection),
                LastCollectionOn = rows.Count == 0 ? null : rows.Max(x => x.BillCreatedOn),
                PendingCount = pending,
                DisputeCount = 0,
                FailedTodayCount = failedToday
            };

            for (var i = 0; i < 7; i++)
            {
                var day = today.AddDays(-i);
                var next = day.AddDays(1);
                var dayRows = rows.Where(x => x.BillCreatedOn >= day && x.BillCreatedOn < next).ToList();

                summary.Last7Days.Add(new ProviderDaySummary
                {
                    Date = day,
                    Count = dayRows.Count,
                    Amount = dayRows.Sum(x => x.TotalCollection)
                });
            }

            return summary;
        }


        /// <summary>
        /// What the application can do for a provider. Karnaphuli Gas is KGDCL, Bakhrabad Gas is BGDCL: the provider row of the
        /// database may be called KGDCL or KARNAPHULI (or have either in its name).
        /// </summary>
        public static string KindOf(string? code, string? name)
        {
            var c = (code ?? string.Empty).Trim().ToUpperInvariant();
            var n = (name ?? string.Empty).Trim().ToUpperInvariant();

            if (c == "BREB") return "BREB";

            if (c == "KGDCL" || c == "KARNAPHULI" || n.Contains("KGDCL") || n.Contains("KARNAPHULI"))
                return "KGDCL";

            if (c == "BGDCL" || c == "BAKHRABAD" || n.Contains("BGDCL") || n.Contains("BAKHRABAD"))
                return "BGDCL";

            return string.Empty;
        }

    }
}