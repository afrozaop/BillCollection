namespace BillCollection.Models.BREB
{
    /// <summary>What the last login to ICBS looked like (for the connection check).</summary>
    public class BREBLoginInfo
    {
        public DateTime At { get; set; }

        /// <summary>"username/password" (counts against the daily limit) or "refresh token".</summary>
        public string Method { get; set; } = string.Empty;

        public int ExpiresInMinutes { get; set; }
        public string? AuthenticationLimit { get; set; }
        public bool HasRefreshToken { get; set; }
        public double? RefreshLifetimeMinutes { get; set; }
    }

    public enum BREBCheckVerdict
    {
        Pass,       // BREB behaves as the specification says
        Fail,       // something is wrong
        Info,       // BREB answered differently / something worth knowing - not necessarily wrong
        Skipped
    }

    public class BREBCheckResult
    {
        public string Name { get; set; } = string.Empty;
        public string Expected { get; set; } = string.Empty;
        public string Actual { get; set; } = string.Empty;
        public BREBCheckVerdict Verdict { get; set; }
        public string? Note { get; set; }
        public long Milliseconds { get; set; }
    }

    public class BREBDiagnosticsInput
    {
        /// <summary>An account of BREB's TEST environment. Querying it locks the bill for a few minutes.</summary>
        public string? TestSmsAccountNo { get; set; }
        public string? BranchRoutingNo { get; set; }
        public string? PayerId { get; set; }
    }

    public class BREBDiagnosticsReport
    {
        public DateTime RanOn { get; set; }
        public string BaseUrl { get; set; } = string.Empty;
        public bool UseMock { get; set; }
        public int PayerTypeId { get; set; }
        public List<BREBCheckResult> Checks { get; set; } = new();

        public int Passed => Checks.Count(c => c.Verdict == BREBCheckVerdict.Pass);
        public int Failed => Checks.Count(c => c.Verdict == BREBCheckVerdict.Fail);
        public int Infos => Checks.Count(c => c.Verdict == BREBCheckVerdict.Info);
        public int Skipped => Checks.Count(c => c.Verdict == BREBCheckVerdict.Skipped);
    }

    public class BREBDiagnosticsPageViewModel
    {
        public BREBDiagnosticsInput Input { get; set; } = new();
        public BREBDiagnosticsReport? Report { get; set; }
        public bool UseMock { get; set; }
        public string BaseUrl { get; set; } = string.Empty;
    }
}
