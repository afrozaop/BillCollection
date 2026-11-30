namespace BillCollection.Models.KGDCL
{
    /// <summary>Settings of the Karnaphuli Gas (KGDCL) bill collection API ("KGDCL" section of appsettings.json).</summary>
    public class KGDCLOptions
    {
        /// <summary>e.g. http://host:8080/karnaphuliapp/api/customerBill/  (bill query and payment)</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Base address of the reconcile API (custWise/..., bankWise/...). Empty = BaseUrl.</summary>
        public string ReconUrl { get; set; } = string.Empty;

        public string UserId { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        /// <summary>The bank's name as KGDCL knows it (first segment of every payment URL).</summary>
        public string BankName { get; set; } = string.Empty;

        public int TimeoutSeconds { get; set; } = 60;

        /// <summary>true = no call to KGDCL (test accounts); false = the real API.</summary>
        public bool UseMock { get; set; } = true;
    }
}
