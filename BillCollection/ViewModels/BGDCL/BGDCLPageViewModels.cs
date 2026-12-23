using BillCollection.Models.BGDCL;

namespace BillCollection.ViewModels.BGDCL
{
    public class BGDCLBillPageViewModel
    {
        public BGDCLBillQuery Query { get; set; } = new();
        public BGDCLBillView? Bill { get; set; }
        public bool IsMockMode { get; set; }
    }

    public class BGDCLCollectionListViewModel
    {
        public DateTime Date { get; set; }
        public List<BGDCLTransaction> Items { get; set; } = new();
        public bool IsMockMode { get; set; }

        /// <summary>true = the list of ALL Pending payments (every day), not one day.</summary>
        public bool OnlyPending { get; set; }

        public int SuccessCount => Items.Count(x => x.TxnStatus == "Success");
        public decimal SuccessAmount => Items.Where(x => x.TxnStatus == "Success").Sum(x => x.TotalCollection);
        public int PendingCount => Items.Count(x => x.TxnStatus == "Pending");
    }

    public class BGDCLChequeListViewModel
    {
        public List<BGDCLPendingPayment> Items { get; set; } = new();
        public bool IncludeSettled { get; set; }
        public bool IsMockMode { get; set; }

        public int HeldCount => Items.Count(x => x.PendingStatus == "Pending");
    }
}
