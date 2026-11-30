using BillCollection.Interfaces;
using BillCollection.Models;
using BillCollection.Models.ViewModels;
using BillCollection.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using BillCollection.ViewModels.BREB;   

namespace BillCollection.Controllers
{
    [Authorize(Roles = "HeadOffice")]
    public class AdminController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IAdminService _adminService;
        private readonly IAccountService _accountService;
        private readonly IBREBPasswordService _brebPasswordService;
        private readonly IBREBDiagnosticsService _brebDiagnostics;
        private readonly Microsoft.Extensions.Caching.Memory.IMemoryCache _cache;

        public AdminController(
            ApplicationDbContext context,
            IAdminService adminService,
            IAccountService accountService,
            IBREBPasswordService brebPasswordService,
            IBREBDiagnosticsService brebDiagnostics,
            Microsoft.Extensions.Caching.Memory.IMemoryCache cache)
        {
            _context = context;
            _adminService = adminService;
            _accountService = accountService;
            _brebPasswordService = brebPasswordService;
            _brebDiagnostics = brebDiagnostics;
            _cache = cache;
        }

        // =========================================================
        // ADMIN DASHBOARD
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var branchCount =
                await _adminService.GetBranchCountAsync();

            var userCount =
                await _adminService.GetUserCountAsync();

            var providerCount =
                await _adminService.GetProviderCountAsync();

            var assignmentCount =
                await _adminService.GetAssignmentCountAsync();

            ViewBag.BranchCount = branchCount;
            ViewBag.UserCount = userCount;
            ViewBag.ProviderCount = providerCount;
            ViewBag.AssignmentCount = assignmentCount;

            return View();
        }


        // =========================================================
        // USERS LIST
        // Search + Pagination
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> Users(
            string? search,
            int page = 1,
            int pageSize = 25)
        {
            if (page < 1)
            {
                page = 1;
            }

            if (pageSize < 1)
            {
                pageSize = 25;
            }

            if (pageSize > 100)
            {
                pageSize = 100;
            }

            var result =
                await _adminService.GetUsersAsync(
                    search,
                    page,
                    pageSize);

            var model = new UserListViewModel
            {
                Users = result.Users,
                Search = search,
                Page = page,
                PageSize = pageSize,
                TotalRecords = result.TotalRecords
            };

            return View(model);
        }


        // =========================================================
        // CREATE USER - GET
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> CreateUser()
        {
            var model = new CreateUserViewModel
            {
                Role = "Branch",
                IsActive = true,
                Branches =
                    await _adminService.GetActiveBranchesAsync()
            };

            return View(model);
        }


        // =========================================================
        // CREATE USER - POST
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateUser(
            CreateUserViewModel model)
        {
            // -----------------------------------------------------
            // Username validation
            // -----------------------------------------------------

            if (!string.IsNullOrWhiteSpace(model.Username))
            {
                var usernameExists =
                    await _adminService.UsernameExistsAsync(
                        model.Username.Trim());

                if (usernameExists)
                {
                    ModelState.AddModelError(
                        "Username",
                        "This username already exists.");
                }
            }


            // -----------------------------------------------------
            // Branch validation
            // -----------------------------------------------------

            if (model.Role == "Branch" &&
                !model.BranchId.HasValue)
            {
                ModelState.AddModelError(
                    "BranchId",
                    "Please select a branch.");
            }


            // -----------------------------------------------------
            // If validation fails
            // -----------------------------------------------------

            if (!ModelState.IsValid)
            {
                model.Branches =
                    await _adminService
                        .GetActiveBranchesAsync();

                return View(model);
            }


            // -----------------------------------------------------
            // Get selected branch
            // -----------------------------------------------------

            string? branchRoutingNumber = null;

            if (model.Role == "Branch")
            {
                var branches =
                    await _adminService
                        .GetActiveBranchesAsync();

                var branch =
                    branches.FirstOrDefault(
                        x => x.Id == model.BranchId!.Value);

                if (branch == null)
                {
                    ModelState.AddModelError(
                        "BranchId",
                        "Selected branch is invalid.");

                    model.Branches = branches;

                    return View(model);
                }

                branchRoutingNumber =
                    branch.RoutingNumber;
            }


            // -----------------------------------------------------
            // Create AppUser object
            // -----------------------------------------------------

            var user = new AppUser
            {
                Username =
                    model.Username.Trim(),

                DisplayName =
                    model.DisplayName.Trim(),

                Role =
                    model.Role,

                BranchId =
                    model.Role == "Branch"
                        ? model.BranchId
                        : null,

                BranchRoutingNumber =
                    model.Role == "Branch"
                        ? branchRoutingNumber
                        : null,

                Email =
                    string.IsNullOrWhiteSpace(model.Email)
                        ? null
                        : model.Email.Trim(),

                MobileNumber =
                    string.IsNullOrWhiteSpace(model.MobileNumber)
                        ? null
                        : model.MobileNumber.Trim(),

                Designation =
                    string.IsNullOrWhiteSpace(model.Designation)
                        ? null
                        : model.Designation.Trim(),

                EmployeeId =
                    string.IsNullOrWhiteSpace(model.EmployeeId)
                        ? null
                        : model.EmployeeId.Trim(),

                CanEditCbsDetails =
                    model.CanEditCbsDetails,

                IsActive =
                    model.IsActive
            };


            // -----------------------------------------------------
            // Created By
            // -----------------------------------------------------

            var createdBy =
                User.Identity?.Name
                ?? "HeadOffice";


            // -----------------------------------------------------
            // Save User
            // Password will be hashed inside AdminService
            // -----------------------------------------------------

            await _adminService.CreateUserAsync(
                user,
                model.Password,
                createdBy);


            // -----------------------------------------------------
            // Success
            // -----------------------------------------------------

            TempData["Success"] =
                "User created successfully.";


            return RedirectToAction(
                nameof(Users));
        }


        // =========================================================
        // BILL PROVIDERS
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> BillProviders()
        {
            var providers =
                await _adminService
                    .GetBillProvidersAsync();

            return View(providers);
        }


        // =========================================================
        // DELETE BILL PROVIDER
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteBillProvider(
            int id)
        {
            await _adminService
                .DeleteBillProviderAsync(id);

            return RedirectToAction(
                nameof(BillProviders));
        }


        // =========================================================
        // DEACTIVATE BILL PROVIDER
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeactivateBillProvider(
            int id)
        {
            await _adminService
                .DeactivateBillProviderAsync(id);

            return RedirectToAction(
                nameof(BillProviders));
        }


        // =========================================================
        // ACTIVATE BILL PROVIDER
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ActivateBillProvider(
            int id)
        {
            await _adminService
                .ActivateBillProviderAsync(id);

            return RedirectToAction(
                nameof(BillProviders));
        }


        // =========================================================
        // CREATE BILL PROVIDER - GET
        // =========================================================

        [HttpGet]
        public IActionResult CreateBillProvider()
        {
            return View();
        }


        // =========================================================
        // CREATE BILL PROVIDER - POST
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateBillProvider(
            BillProvider provider)
        {
            if (!ModelState.IsValid)
            {
                return View(provider);
            }

            var success =
                await _adminService
                    .CreateBillProviderAsync(provider);

            if (!success)
            {
                ModelState.AddModelError(
                    "",
                    "Unable to create bill provider.");

                return View(provider);
            }

            TempData["Success"] =
                "Bill Provider created successfully.";

            return RedirectToAction(
                nameof(BillProviders));
        }


        // =========================================================
        // BRANCH PROVIDER ACCESS - GET
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> BranchProviderAccess(
            int? branchId)
        {
            var branches =
                await _adminService
                    .GetActiveBranchesAsync();

            var providers =
                await _adminService
                    .GetActiveProvidersAsync();

            var selectedProviderIds =
                new List<int>();

            if (branchId.HasValue)
            {
                selectedProviderIds =
                    await _adminService
                        .GetSelectedProviderIdsAsync(
                            branchId.Value);
            }

            ViewBag.Branches = branches;
            ViewBag.Providers = providers;
            ViewBag.SelectedProviderIds =
                selectedProviderIds;
            ViewBag.SelectedBranchId =
                branchId;

            return View();
        }


        // =========================================================
        // BRANCH PROVIDER ACCESS - POST
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BranchProviderAccess(
            int branchId,
            int[] providerIds)
        {
            var createdBy =
                User.Identity?.Name;

            providerIds ??=
                Array.Empty<int>();

            var success =
                await _adminService
                    .SaveBranchProviderAccessAsync(
                        branchId,
                        providerIds,
                        createdBy);

            if (!success)
            {
                TempData["Error"] =
                    "Branch not found.";

                return RedirectToAction(
                    nameof(BranchProviderAccess),
                    new { branchId });
            }

            TempData["Success"] =
                "Branch provider access updated successfully.";

            return RedirectToAction(
                nameof(BranchProviderAccess),
                new { branchId });
        }


        // =========================================================
        // EDIT BILL PROVIDER - GET
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> EditBillProvider(
            int id)
        {
            var provider =
                await _adminService
                    .GetBillProviderAsync(id);

            if (provider == null)
            {
                return NotFound();
            }

            return View(provider);
        }


        // =========================================================
        // EDIT BILL PROVIDER - POST
        // =========================================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditBillProvider(
            int id,
            BillProvider provider)
        {
            if (id != provider.Id)
            {
                return NotFound();
            }

            if (!ModelState.IsValid)
            {
                return View(provider);
            }

            var success =
                await _adminService
                    .UpdateBillProviderAsync(
                        id,
                        provider);

            if (!success)
            {
                ModelState.AddModelError(
                    "",
                    "Unable to update bill provider.");

                return View(provider);
            }

            TempData["Success"] =
                "Bill Provider updated successfully.";

            return RedirectToAction(
                nameof(BillProviders));
        }

        // =========================================================
        // RESET BRANCH USER PASSWORD
        // =========================================================

        // GET:
        // /Admin/ResetPassword/1050

        [HttpGet]
        public async Task<IActionResult> ResetPassword(long id)
        {
            var user = await _context.AppUsers
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id);

            if (user == null)
            {
                return NotFound();
            }

            return View(user);
        }


        // =========================================================
        // CONFIRM RESET PASSWORD
        // =========================================================

        // POST:
        // /Admin/ResetPasswordConfirm/1050

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPasswordConfirm(long id)
        {
            var user = await _context.AppUsers
                .FirstOrDefaultAsync(x => x.Id == id);

            if (user == null)
            {
                return NotFound();
            }


            // -----------------------------------------------------
            // DEFAULT PASSWORD
            // -----------------------------------------------------

            const string defaultPassword =
                "Test@12345";


            // -----------------------------------------------------
            // USE SAME HASH METHOD AS ACCOUNT SERVICE
            // -----------------------------------------------------

            user.PasswordHash =
                _accountService.CreatePasswordHash(
                    defaultPassword);

            // forces "change password" at the next login
            user.LastLoginDate = null;


            // -----------------------------------------------------
            // SAVE
            // -----------------------------------------------------

            await _context.SaveChangesAsync();


            // -----------------------------------------------------
            // SUCCESS MESSAGE
            // -----------------------------------------------------

            TempData["Success"] =
                $"Password for {user.Username} has been reset successfully.";


            // -----------------------------------------------------
            // BACK TO USERS
            // -----------------------------------------------------

            return RedirectToAction(
                nameof(Users));
        }

        // =========================================================
        // CREATE PBKDF2 PASSWORD HASH
        // =========================================================

        private string CreatePasswordHash(string password)
        {
            const int iterations = 100000;

            using var rng =
                RandomNumberGenerator.Create();

            byte[] salt = new byte[16];

            rng.GetBytes(salt);


            using var pbkdf2 =
                new Rfc2898DeriveBytes(
                    password,
                    salt,
                    iterations,
                    HashAlgorithmName.SHA256);


            byte[] hash =
                pbkdf2.GetBytes(32);


            return
                $"{iterations}." +
                $"{Convert.ToBase64String(salt)}." +
                $"{Convert.ToBase64String(hash)}";
        }




        // =========================================================
        // BREB ADMIN COLLECTION REPORT
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> BREBCollectionReport(
            DateTime? collectionDate,
            string? branchCode)
        {
            // Default date: Today
            var selectedDate = collectionDate?.Date
                               ?? DateTime.Today;

            // Load report
            var model =
                await _adminService.GetBREBAdminCollectionReportAsync(
                    selectedDate,
                    branchCode);

            return View(model);
        }




        [HttpGet]
        public async Task<IActionResult> BREBUnsuccessfulReport(
            DateTime? collectionDate,
            string? branchCode)
        {
            var selectedDate = collectionDate?.Date ?? DateTime.Today;

            var model = await _adminService
                .GetBREBAdminUnsuccessfulReportAsync(
                    selectedDate,
                    branchCode);

            return View(model);
        }




        // =========================================================
        // BREB ADMIN SUMMARY REPORT (per branch, per day)
        // =========================================================

        [HttpGet]
        public async Task<IActionResult> BREBSummaryReport(
            DateTime? from,
            DateTime? to,
            string? branchCode)
        {
            var start = from?.Date ?? DateTime.Today;
            var end = to?.Date ?? start;

            var model =
                await _adminService.GetBREBAdminSummaryReportAsync(
                    start,
                    end,
                    branchCode);

            return View(model);
        }

        [HttpGet]
        public async Task<IActionResult> BREBSummaryReportCsv(
            DateTime? from,
            DateTime? to,
            string? branchCode)
        {
            var start = from?.Date ?? DateTime.Today;
            var end = to?.Date ?? start;

            var model =
                await _adminService.GetBREBAdminSummaryReportAsync(
                    start,
                    end,
                    branchCode);

            static string Q(string? value) =>
                "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";

            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();

            sb.AppendLine("Branch Code,Branch Name,Collection Date,No Of Txn,Revenue,Vat,Txn Amount");

            foreach (var branch in model.Branches)
            {
                foreach (var day in branch.Days)
                {
                    sb.AppendLine(string.Join(",",
                        Q(branch.BranchCode),
                        Q(branch.BranchName),
                        day.Date.ToString("yyyy-MM-dd", inv),
                        day.TxnCount.ToString(inv),
                        day.Revenue.ToString("0.00", inv),
                        day.Vat.ToString("0.00", inv),
                        day.Amount.ToString("0.00", inv)));
                }
            }

            sb.AppendLine(string.Join(",",
                "\"Grand Total\"", "\"\"", "\"\"",
                model.GrandTxnCount.ToString(inv),
                model.GrandRevenue.ToString("0.00", inv),
                model.GrandVat.ToString("0.00", inv),
                model.GrandAmount.ToString("0.00", inv)));

            var preamble = new System.Text.UTF8Encoding(true).GetPreamble();
            var bytes = preamble
                .Concat(System.Text.Encoding.UTF8.GetBytes(sb.ToString()))
                .ToArray();

            return File(
                bytes,
                "text/csv",
                $"BREB_Summary_{start:yyyyMMdd}_{end:yyyyMMdd}.csv");
        }


        // =========================================================
        // BREB API PASSWORD (ICBS /authenticate/changepassword)
        // =========================================================

        [HttpGet]
        public IActionResult BREBApiPassword()
        {
            return View(_brebPasswordService.GetStatus());
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BREBApiPasswordChange(
            string newPassword,
            string confirmPassword,
            CancellationToken cancellationToken)
        {
            if (newPassword != confirmPassword)
            {
                TempData["Error"] = "The two passwords do not match.";
                return RedirectToAction(nameof(BREBApiPassword));
            }

            ShowPasswordResult(
                await _brebPasswordService.ChangeAtBrebAsync(
                    newPassword, User.Identity?.Name, cancellationToken));

            return RedirectToAction(nameof(BREBApiPassword));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult BREBApiPasswordStore(
            string newPassword,
            string confirmPassword)
        {
            if (newPassword != confirmPassword)
            {
                TempData["Error"] = "The two passwords do not match.";
                return RedirectToAction(nameof(BREBApiPassword));
            }

            ShowPasswordResult(
                _brebPasswordService.StoreOnly(newPassword, User.Identity?.Name));

            return RedirectToAction(nameof(BREBApiPassword));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BREBApiConnectionTest(
            CancellationToken cancellationToken)
        {
            ShowPasswordResult(
                await _brebPasswordService.TestConnectionAsync(cancellationToken));

            return RedirectToAction(nameof(BREBApiPassword));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult BREBApiPasswordClear()
        {
            ShowPasswordResult(_brebPasswordService.UseAppSettingsPassword());

            return RedirectToAction(nameof(BREBApiPassword));
        }

        private void ShowPasswordResult(BillCollection.Models.BREB.BREBPasswordResult result)
        {
            if (!result.Success)
            {
                TempData["Error"] = result.Message;
            }
            else if (!result.SavedLocally)
            {
                TempData["Warning"] = result.Message;
            }
            else
            {
                TempData["Success"] = result.Message;
            }
        }


        // =========================================================
        // BREB CONNECTION CHECK (read-only conformance probe)
        // =========================================================

        private string DiagnosticsCacheKey => "breb-connection-check:" + User.Identity?.Name;

        private BillCollection.Models.BREB.BREBDiagnosticsPageViewModel DiagnosticsPage(
            BillCollection.Models.BREB.BREBDiagnosticsInput input,
            BillCollection.Models.BREB.BREBDiagnosticsReport? report)
        {
            var status = _brebPasswordService.GetStatus();

            return new BillCollection.Models.BREB.BREBDiagnosticsPageViewModel
            {
                Input = input,
                Report = report,
                UseMock = status.UseMock,
                BaseUrl = status.BaseUrl
            };
        }

        [HttpGet]
        public IActionResult BREBConnectionCheck()
        {
            _cache.TryGetValue(DiagnosticsCacheKey, out BillCollection.Models.BREB.BREBDiagnosticsReport? last);

            return View(DiagnosticsPage(new BillCollection.Models.BREB.BREBDiagnosticsInput(), last));
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> BREBConnectionCheck(
            BillCollection.Models.BREB.BREBDiagnosticsInput input,
            CancellationToken cancellationToken)
        {
            input.PayerId = User.Identity?.Name;

            var report = await _brebDiagnostics.RunAsync(input, cancellationToken);

            _cache.Set(DiagnosticsCacheKey, report, TimeSpan.FromHours(2));

            return View(DiagnosticsPage(input, report));
        }

        [HttpGet]
        public IActionResult BREBConnectionCheckReport()
        {
            if (!_cache.TryGetValue(DiagnosticsCacheKey, out BillCollection.Models.BREB.BREBDiagnosticsReport? report) || report == null)
            {
                TempData["Error"] = "There is no report to download yet. Run the checks first.";
                return RedirectToAction(nameof(BREBConnectionCheck));
            }

            var bytes = new System.Text.UTF8Encoding(true).GetPreamble()
                .Concat(System.Text.Encoding.UTF8.GetBytes(_brebDiagnostics.ToText(report)))
                .ToArray();

            return File(bytes, "text/plain", $"BREB_connection_check_{report.RanOn:yyyyMMdd_HHmm}.txt");
        }

    }
}