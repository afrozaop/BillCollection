using BillCollection.Models.KGDCL;

namespace BillCollection.ViewModels.KGDCL
{
    public class KGDCLTransactionReportViewModel
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public string? Status { get; set; }
        public string? BillType { get; set; }
        public bool IsMockMode { get; set; }
        public List<KGDCLTransaction> Items { get; set; } = new();

        public int SuccessCount => Items.Count(x => x.TxnStatus == "Success");
        public decimal SuccessAmount => Items.Where(x => x.TxnStatus == "Success").Sum(x => x.TotalCollection);
        public decimal SuccessAit => Items.Where(x => x.TxnStatus == "Success").Sum(x => x.AITAmount ?? 0m);
        public int PendingCount => Items.Count(x => x.TxnStatus == "Pending");
        public int FailedCount => Items.Count(x => x.TxnStatus == "Failed");
    }

    public class KGDCLDepositPageViewModel
    {
        public KGDCLDepositReport Report { get; set; } = new();
        public bool IsMockMode { get; set; }

        /// <summary>Pending payments of that day: they are NOT in the report until KGDCL has confirmed them.</summary>
        public int PendingCount { get; set; }
    }

    public class KGDCLAdminReportViewModel
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public bool IsMockMode { get; set; }
        public List<KGDCLBranchSummary> Branches { get; set; } = new();

        public int BillCount => Branches.Sum(x => x.BillCount);
        public decimal TotalCollection => Branches.Sum(x => x.TotalCollection);
        public decimal AitAmount => Branches.Sum(x => x.AitAmount);
        public decimal RevStamp => Branches.Sum(x => x.RevStamp);
        public int PendingCount => Branches.Sum(x => x.PendingCount);
        public int FailedCount => Branches.Sum(x => x.FailedCount);
    }
}
