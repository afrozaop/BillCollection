using BillCollection.Interfaces;
using BillCollection.Services;
using BillCollection.ViewModels.KGDCL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BillCollection.Controllers
{
    /// <summary>Head office reports of the KGDCL (Karnaphuli Gas) collection: all branches.</summary>
    [Authorize(Roles = "HeadOffice")]
    public class KGDCLAdminController : Controller
    {
        private readonly IKGDCLReportService _reports;
        private readonly IKGDCLService _service;

        public KGDCLAdminController(IKGDCLReportService reports, IKGDCLService service)
        {
            _reports = reports;
            _service = service;
        }

        /// <summary>Branch-wise collection of a date range. detail = a CSV of every transaction of all branches.</summary>
        [HttpGet]
        public async Task<IActionResult> Report(
            DateTime? from, DateTime? to, bool export, bool detail, CancellationToken cancellationToken)
        {
            var start = (from ?? DateTime.Today).Date;
            var end = (to ?? start).Date;
            if (end < start) (start, end) = (end, start);

            if (export && detail)
            {
                var all = await _reports.GetTransactionsAsync(null, start, end, null, null, cancellationToken);
                return File(KGDCLCsv.Transactions(all, true), "text/csv; charset=utf-8",
                    $"KGDCL_AllTransactions_{start:yyyyMMdd}_{end:yyyyMMdd}.csv");
            }

            var branches = await _reports.GetBranchSummaryAsync(start, end, cancellationToken);

            if (export)
                return File(KGDCLCsv.BranchSummary(branches), "text/csv; charset=utf-8",
                    $"KGDCL_BranchSummary_{start:yyyyMMdd}_{end:yyyyMMdd}.csv");

            return View(new KGDCLAdminReportViewModel
            {
                From = start, To = end, Branches = branches, IsMockMode = _service.IsMockMode
            });
        }

        /// <summary>Our total of one day against KGDCL's own count and total for the bank (bankWise).</summary>
        [HttpGet]
        public async Task<IActionResult> Reconcile(DateTime? date, CancellationToken cancellationToken)
        {
            var day = (date ?? DateTime.Today).Date;
            return View(await _reports.ReconcileAsync(day, cancellationToken));
        }
    }
}
