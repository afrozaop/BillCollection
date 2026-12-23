namespace BillCollection.Models.BGDCL
{
    /// <summary>Settings of the Bakhrabad Gas (BGDCL) bill collection API ("BGDCL" section of appsettings.json).</summary>
    public class BGDCLOptions
    {
        /// <summary>e.g. http://host:port/bgdclBillingApp/api/v1/customerBill/  (bill query and payment)</summary>
        public string BaseUrl { get; set; } = string.Empty;

        /// <summary>Base address of the reconcile API (custWise/..., bankWise/...). Empty = BaseUrl.</summary>
        public string ReconUrl { get; set; } = string.Empty;

        public string UserId { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;

        /// <summary>The bank's name as BGDCL knows it (first segment of every payment URL).</summary>
        public string BankName { get; set; } = string.Empty;

        public int TimeoutSeconds { get; set; } = 60;

        /// <summary>true = no call to BGDCL (test accounts); false = the real API.</summary>
        public bool UseMock { get; set; } = true;
    }
}
