using BillCollection.Interfaces;
using BillCollection.Models;
using BillCollection.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using BillCollection.Models.BREB;
using BillCollection.Models.KGDCL;
using BillCollection.Models.BGDCL;
using Serilog;


var builder = WebApplication.CreateBuilder(args);

// =========================================================
// LOGGING - SERILOG
// =========================================================

builder.Host.UseSerilog((context, configuration) =>
{
    configuration
        .MinimumLevel.Information()
        .WriteTo.Console()
        .WriteTo.File(
            path: "Logs/BREB/breb-.log",
            rollingInterval: RollingInterval.Day,
            retainedFileCountLimit: 30,
            shared: true,
            outputTemplate:
                "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}{Exception}"
        );
});




// =========================================================
// MVC
// =========================================================

builder.Services.AddControllersWithViews();

// =========================================================
// DATABASE
// =========================================================

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration
            .GetConnectionString("DefaultConnection")
    ));

// =========================================================
// SERVICES
// =========================================================

builder.Services.AddScoped<
    IAccountService,
    AccountService>();

builder.Services.AddScoped<
    IAdminService,
    AdminService>();

builder.Services.AddScoped<
    IBranchService,
    BranchService>();
builder.Services.Configure<BREBOptions>(
    builder.Configuration.GetSection("BREB"));

// ---- BREB / ICBS payment API ----
builder.Services.AddMemoryCache();

builder.Services.AddHttpClient("BREB", (sp, client) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BREBOptions>>().Value;

    if (!string.IsNullOrWhiteSpace(o.BaseUrl))
        client.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/");

    client.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});

builder.Services.AddSingleton<IBREBTokenProvider, BREBTokenProvider>();
builder.Services.AddSingleton<IBREBCredentialStore, BREBCredentialStore>();
builder.Services.AddScoped<IBREBPasswordService, BREBPasswordService>();
builder.Services.AddScoped<IBREBDiagnosticsService, BREBDiagnosticsService>();

// ---- KGDCL (Karnaphuli Gas) bill collection API ----
builder.Services.Configure<KGDCLOptions>(builder.Configuration.GetSection("KGDCL"));

builder.Services.AddHttpClient(KGDCLApiClient.ClientName, (sp, client) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<KGDCLOptions>>().Value;

    if (!string.IsNullOrWhiteSpace(o.BaseUrl))
        client.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/");

    client.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});

builder.Services.AddHttpClient(KGDCLApiClient.ReconClientName, (sp, client) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<KGDCLOptions>>().Value;
    var url = string.IsNullOrWhiteSpace(o.ReconUrl) ? o.BaseUrl : o.ReconUrl;

    if (!string.IsNullOrWhiteSpace(url))
        client.BaseAddress = new Uri(url.TrimEnd('/') + "/");

    client.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});

builder.Services.AddScoped<IKGDCLApiClient, KGDCLApiClient>();
builder.Services.AddScoped<IKGDCLService, KGDCLService>();
builder.Services.AddScoped<IKGDCLReportService, KGDCLReportService>();

// ---- BGDCL (Bakhrabad Gas) bill collection API ----
builder.Services.Configure<BGDCLOptions>(builder.Configuration.GetSection("BGDCL"));

builder.Services.AddHttpClient(BGDCLApiClient.ClientName, (sp, client) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BGDCLOptions>>().Value;

    if (!string.IsNullOrWhiteSpace(o.BaseUrl))
        client.BaseAddress = new Uri(o.BaseUrl.TrimEnd('/') + "/");

    client.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});

builder.Services.AddHttpClient(BGDCLApiClient.ReconClientName, (sp, client) =>
{
    var o = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<BGDCLOptions>>().Value;
    var url = string.IsNullOrWhiteSpace(o.ReconUrl) ? o.BaseUrl : o.ReconUrl;

    if (!string.IsNullOrWhiteSpace(url))
        client.BaseAddress = new Uri(url.TrimEnd('/') + "/");

    client.Timeout = TimeSpan.FromSeconds(o.TimeoutSeconds);
});

builder.Services.AddScoped<IBGDCLApiClient, BGDCLApiClient>();
builder.Services.AddScoped<IBGDCLService, BGDCLService>();
builder.Services.AddScoped<IBGDCLReportService, BGDCLReportService>();
builder.Services.AddScoped<IBREBApiClient, BREBApiClient>();
builder.Services.AddScoped<IBREBService, BREBService>();

// =========================================================
// AUTHENTICATION
// =========================================================

builder.Services.AddAuthentication(
    CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        // Login page
        options.LoginPath =
            "/Account/Login";

        // Access denied page
        options.AccessDeniedPath =
            "/Account/AccessDenied";

        // Unique authentication cookie
        options.Cookie.Name =
            "BillCollection.Auth";

        options.Cookie.HttpOnly = true;

        options.Cookie.SecurePolicy =
            CookieSecurePolicy.SameAsRequest;

        options.Cookie.SameSite =
            SameSiteMode.Lax;

        options.Cookie.IsEssential = true;

        // Login session
        options.ExpireTimeSpan =
            TimeSpan.FromHours(8);

        options.SlidingExpiration = true;

        // =====================================================
        // VALIDATE COOKIE
        // =====================================================

        options.Events =
            new CookieAuthenticationEvents
            {
                OnValidatePrincipal =
                    async context =>
                    {
                        // Development environment এ
                        // application restart হলে নতুন
                        // application instance তৈরি হবে।
                        //
                        // এখানে এখন কোনো extra validation
                        // করা হচ্ছে না।

                        await Task.CompletedTask;
                    }
            };
    });

// =========================================================
// BUILD APPLICATION
// =========================================================

var app = builder.Build();

// =========================================================
// ERROR HANDLING
// =========================================================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(
        "/Home/Error");

    app.UseHsts();
}

// =========================================================
// HTTP PIPELINE
// =========================================================

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseRouting();

// Authentication must come before Authorization
app.UseAuthentication();

// First login / password reset: only the Change Password page (and Logout) may be used
// until the password has been changed.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        context.User.HasClaim("MustChangePassword", "true"))
    {
        var path = context.Request.Path;

        var allowed =
            path.StartsWithSegments("/Account/ChangePassword", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/Account/Logout", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/Account/AccessDenied", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/_framework", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/_vs", StringComparison.OrdinalIgnoreCase);

        if (!allowed)
        {
            context.Response.Redirect("/Account/ChangePassword");
            return;
        }
    }

    await next();
});

app.UseAuthorization();

// =========================================================
// DEFAULT ROUTE
// =========================================================

app.MapControllerRoute(
    name: "default",
    pattern:
        "{controller=Account}/{action=Login}/{id?}");

app.Run();