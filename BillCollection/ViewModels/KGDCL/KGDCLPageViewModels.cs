using BillCollection.Models.KGDCL;

namespace BillCollection.ViewModels.KGDCL
{
    public class KGDCLBillPageViewModel
    {
        public KGDCLBillQuery Query { get; set; } = new();
        public KGDCLBillView? Bill { get; set; }
        public bool IsMockMode { get; set; }
    }

    public class KGDCLCollectionListViewModel
    {
        public DateTime Date { get; set; }
        public List<KGDCLTransaction> Items { get; set; } = new();
        public bool IsMockMode { get; set; }

        /// <summary>true = the list of ALL Pending payments (every day), not one day.</summary>
        public bool OnlyPending { get; set; }

        public int SuccessCount => Items.Count(x => x.TxnStatus == "Success");
        public decimal SuccessAmount => Items.Where(x => x.TxnStatus == "Success").Sum(x => x.TotalCollection);
        public int PendingCount => Items.Count(x => x.TxnStatus == "Pending");
    }

    public class KGDCLChequeListViewModel
    {
        public List<KGDCLPendingPayment> Items { get; set; } = new();
        public bool IncludeSettled { get; set; }
        public bool IsMockMode { get; set; }

        public int HeldCount => Items.Count(x => x.PendingStatus == "Pending");
    }
}
