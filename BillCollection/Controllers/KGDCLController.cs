using BillCollection.Interfaces;
using BillCollection.Models.KGDCL;
using BillCollection.Services;
using BillCollection.ViewModels.KGDCL;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BillCollection.Controllers
{
    [Authorize(Roles = "Branch")]
    public class KGDCLController : Controller
    {
        private readonly IKGDCLService _service;
        private readonly IKGDCLReportService _reports;

        public KGDCLController(IKGDCLService service, IKGDCLReportService reports)
        {
            _service = service;
            _reports = reports;
        }

        private string ModePrefix => _service.IsMockMode ? "TEST MODE: " : string.Empty;

        private bool TryGetBranchId(out int branchId) =>
            int.TryParse(User.FindFirst("BranchId")?.Value, out branchId);

        public IActionResult Index()
        {
            ViewBag.IsMockMode = _service.IsMockMode;
            return View();
        }

        // ---------------------------------------------------------------
        // BILL QUERY
        // ---------------------------------------------------------------
        [HttpGet]
        public IActionResult BillCollection()
        {
            return View(new KGDCLBillPageViewModel { IsMockMode = _service.IsMockMode });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BillCollection(
            KGDCLBillQuery query,
            CancellationToken cancellationToken)
        {
            var page = new KGDCLBillPageViewModel { Query = query, IsMockMode = _service.IsMockMode };

            if (!ModelState.IsValid) return View(page);

            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            try
            {
                page.Bill = await _service.QueryBillAsync(
                    branchId, query.BillType, query.CustomerCode, query.MobileNo, query.DemandNoteCode,
                    User.Identity?.Name, cancellationToken);
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", ex.Message);
            }

            return View(page);
        }

        // ---------------------------------------------------------------
        // PAY (cash / advance)
        // ---------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> PayBill(KGDCLPayForm form, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            // "3400.5" is read the same way on every server, whatever its regional settings
            if (!KGDCLService.TryParseMoney(form.ConfirmTotal, out var amount))
            {
                TempData["Error"] = "Please enter a valid amount.";
                return RedirectToAction(nameof(BillCollection));
            }

            KGDCLPaymentExtras? extras = null;

            var isCheque = form.PayMode == "CQ" || form.PayMode == "CC" || form.PayMode == "PC";

            if (form.PayMode == "CH" || form.PayMode == "PO" || isCheque)
            {
                try
                {
                    extras = new KGDCLPaymentExtras
                    {
                        AitAmount = KGDCLService.TryParseMoney(form.AitAmount, out var ait) ? ait : null,
                        ChalanNo = form.ChalanNo, ChalanBank = form.ChalanBank, ChalanBranch = form.ChalanBranch,
                        ChalanDate = ParseDate(form.ChalanDate, "Chalan date"),
                        PayOrderNo = form.PayOrderNo, PayOrderBank = form.PayOrderBank, PayOrderBranch = form.PayOrderBranch,
                        PayOrderDate = ParseDate(form.PayOrderDate, "Pay order date"),
                        PayOrderAuthDate = ParseDate(form.PayOrderAuthDate, "Pay order authorized date"),
                        ChequeNo = form.ChequeNo, ChequeBranch = form.ChequeBranch, ChequeBank = form.ChequeBank,
                        ChequeDate = ParseDate(form.ChequeDate, "Cheque date")
                    };
                }
                catch (Exception ex)
                {
                    TempData["Error"] = ex.Message;
                    return RedirectToAction(nameof(BillCollection));
                }
            }

            if (isCheque)
            {
                try
                {
                    var held = await _service.ReceiveChequeAsync(
                        branchId, form.BillType ?? "NM", form.CustomerCode, form.MobileNo, form.PayMode, amount,
                        User.Identity?.Name, extras!, cancellationToken);

                    TempData["Success"] = ModePrefix + held.Message;
                    return RedirectToAction(nameof(PendingCheques));
                }
                catch (Exception ex)
                {
                    TempData["Error"] = ex.Message;
                    return RedirectToAction(nameof(BillCollection));
                }
            }

            try
            {
                var result = await _service.PayBillAsync(
                    branchId, form.BillType ?? "NM", form.CustomerCode, form.MobileNo, form.DemandNoteCode, form.PayMode, amount,
                    User.Identity?.Name, cancellationToken, extras);

                switch (result.Outcome)
                {
                    case KGDCLPayOutcome.Success:
                        return RedirectToAction(nameof(Success), new { id = result.TransactionRowId });

                    case KGDCLPayOutcome.Pending:
                        TempData["Warning"] = ModePrefix + result.Message;
                        return RedirectToAction(nameof(CollectionList));

                    default:
                        TempData["Error"] = ModePrefix + result.Message;
                        return RedirectToAction(nameof(BillCollection));
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
                return RedirectToAction(nameof(BillCollection));
            }
        }

        /// <summary>HTML date boxes send yyyy-MM-dd. Empty = not given (the service says which one is required).</summary>
        private static DateTime? ParseDate(string? value, string label)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;

            if (!DateTime.TryParseExact(value.Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date))
                throw new Exception($"{label} is not a valid date.");

            return date;
        }

        // ---------------------------------------------------------------
        // CHEQUES (held until they clear)
        // ---------------------------------------------------------------
        [HttpGet]
        public async Task<IActionResult> PendingCheques(bool all, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            return View(new KGDCLChequeListViewModel
            {
                IncludeSettled = all,
                IsMockMode = _service.IsMockMode,
                Items = await _service.GetChequesAsync(branchId, all, cancellationToken)
            });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ClearCheque(int id, bool all, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            try
            {
                var result = await _service.ClearChequeAsync(branchId, id, User.Identity?.Name, cancellationToken);

                switch (result.Outcome)
                {
                    case KGDCLPayOutcome.Success:
                        return RedirectToAction(nameof(Success), new { id = result.TransactionRowId });

                    case KGDCLPayOutcome.Pending:
                        TempData["Warning"] = ModePrefix + result.Message;
                        return RedirectToAction(nameof(CollectionList), new { pending = true });

                    default:
                        TempData["Error"] = ModePrefix + "KGDCL did not take the payment: " + result.Message + " The cheque is still held.";
                        break;
                }
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(PendingCheques), new { all = all ? true : (bool?)null });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelCheque(int id, bool all, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            try
            {
                await _service.CancelChequeAsync(branchId, id, User.Identity?.Name, cancellationToken);
                TempData["Success"] = "The cheque was cancelled: nothing was paid and the bill can be collected again.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(PendingCheques), new { all = all ? true : (bool?)null });
        }

        [HttpGet]
        public async Task<IActionResult> Success(int id, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            var tx = await _service.GetTransactionAsync(branchId, id, cancellationToken);

            if (tx == null || tx.TxnStatus != "Success")
                return RedirectToAction(nameof(CollectionList));

            ViewBag.IsMockMode = _service.IsMockMode;
            return View(tx);
        }

        // ---------------------------------------------------------------
        // REPORTS
        // ---------------------------------------------------------------

        /// <summary>Transactions of a date range (default: today), with a CSV download.</summary>
        [HttpGet]
        public async Task<IActionResult> TransactionReport(
            DateTime? from, DateTime? to, string? status, string? billType, bool export, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            var start = (from ?? DateTime.Today).Date;
            var end = (to ?? start).Date;
            if (end < start) (start, end) = (end, start);

            var items = await _reports.GetTransactionsAsync(branchId, start, end, status, billType, cancellationToken);

            if (export)
                return File(KGDCLCsv.Transactions(items, false), "text/csv; charset=utf-8",
                    $"KGDCL_Transactions_{start:yyyyMMdd}_{end:yyyyMMdd}.csv");

            return View(new KGDCLTransactionReportViewModel
            {
                From = start, To = end, Status = status, BillType = billType,
                IsMockMode = _service.IsMockMode, Items = items
            });
        }

        /// <summary>The slip that goes with the cash to the teller: successful bills of one day by KGDCL account, Tk 10 stamp per bill.</summary>
        [HttpGet]
        public async Task<IActionResult> DepositReport(DateTime? date, bool print, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            var day = (date ?? DateTime.Today).Date;

            var pending = (await _reports.GetTransactionsAsync(branchId, day, day, "Pending", null, cancellationToken)).Count;

            ViewBag.Print = print;

            return View(new KGDCLDepositPageViewModel
            {
                Report = await _reports.GetDepositReportAsync(branchId, day, cancellationToken),
                IsMockMode = _service.IsMockMode,
                PendingCount = pending
            });
        }

        /// <summary>Customer copy and bank copy of a successful payment.</summary>
        [HttpGet]
        public async Task<IActionResult> Receipt(int id, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            var tx = await _service.GetTransactionAsync(branchId, id, cancellationToken);

            if (tx == null || tx.TxnStatus != "Success")
                return RedirectToAction(nameof(CollectionList));

            ViewBag.IsMockMode = _service.IsMockMode;
            return View(tx);
        }

        // ---------------------------------------------------------------
        // COLLECTION LIST
        // ---------------------------------------------------------------
        [HttpGet]
        public async Task<IActionResult> CollectionList(DateTime? date, bool pending, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            var day = date ?? DateTime.Today;

            return View(new KGDCLCollectionListViewModel
            {
                Date = day,
                OnlyPending = pending,
                IsMockMode = _service.IsMockMode,
                Items = pending
                    ? await _service.GetPendingListAsync(branchId, cancellationToken)
                    : await _service.GetCollectionListAsync(branchId, day, cancellationToken)
            });
        }

        // ---------------------------------------------------------------
        // PENDING PAYMENTS (no answer from KGDCL at the time)
        // ---------------------------------------------------------------
        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> CheckPending(int id, DateTime? date, bool pending, CancellationToken cancellationToken)
            => ResolvePending(id, false, date, pending, cancellationToken);

        [HttpPost]
        [ValidateAntiForgeryToken]
        public Task<IActionResult> MarkPendingFailed(int id, DateTime? date, bool pending, CancellationToken cancellationToken)
            => ResolvePending(id, true, date, pending, cancellationToken);

        private async Task<IActionResult> ResolvePending(
            int id, bool markFailed, DateTime? date, bool pending, CancellationToken cancellationToken)
        {
            if (!TryGetBranchId(out var branchId))
                return RedirectToAction("AccessDenied", "Account");

            try
            {
                var result = await _service.ResolvePendingAsync(
                    branchId, id, markFailed, User.Identity?.Name, cancellationToken);

                var key = result.Outcome switch
                {
                    KGDCLResolveOutcome.Confirmed => "Success",
                    KGDCLResolveOutcome.MarkedFailed => "Success",
                    KGDCLResolveOutcome.NotBooked => "Warning",
                    KGDCLResolveOutcome.CannotVerify => "Warning",
                    _ => "Error"
                };

                TempData[key] = result.Message;
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }

            return RedirectToAction(nameof(CollectionList), new
            {
                date = date?.ToString("yyyy-MM-dd"),
                pending = pending ? true : (bool?)null
            });
        }
    }
}
