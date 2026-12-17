namespace BillCollection.Models.KGDCL
{
    /// <summary>One line of the deposit report: all successful bills of one KGDCL account of the day.</summary>
    public class KGDCLDepositLine
    {
        public string Account { get; set; } = string.Empty;
        public int BillCount { get; set; }
        public decimal TotalCollection { get; set; }

        /// <summary>Revenue stamp: Tk 10 for every bill, to be deducted from the KGDCL account after the deposit.</summary>
        public decimal RevStamp { get; set; }
    }

    public class KGDCLDepositReport
    {
        public DateTime Date { get; set; }
        public string BranchCode { get; set; } = string.Empty;
        public string BranchName { get; set; } = string.Empty;
        public List<KGDCLDepositLine> Lines { get; set; } = new();

        public int BillCount => Lines.Sum(x => x.BillCount);
        public decimal TotalCollection => Lines.Sum(x => x.TotalCollection);
        public decimal RevStamp => Lines.Sum(x => x.RevStamp);
    }

    /// <summary>Head office view: one line per branch.</summary>
    public class KGDCLBranchSummary
    {
        public string BranchCode { get; set; } = string.Empty;
        public string BranchName { get; set; } = string.Empty;
        public int BillCount { get; set; }
        public decimal TotalCollection { get; set; }
        public decimal AitAmount { get; set; }
        public decimal RevStamp { get; set; }
        public int PendingCount { get; set; }
        public int FailedCount { get; set; }
    }

    public class KGDCLReconcileReport
    {
        public DateTime Date { get; set; }

        /// <summary>Our successful payments of the day, all branches.</summary>
        public int LocalCount { get; set; }
        public decimal LocalCash { get; set; }
        public decimal LocalAit { get; set; }
        public int PendingCount { get; set; }
        public List<KGDCLBranchSummary> Branches { get; set; } = new();

        /// <summary>false = KGDCL was not asked (test mode) or did not answer.</summary>
        public bool KgdclAnswered { get; set; }
        public int? KgdclCount { get; set; }
        public decimal? KgdclAmount { get; set; }

        /// <summary>What was wrong / why KGDCL could not be asked.</summary>
        public string? Message { get; set; }
        public bool IsMockMode { get; set; }

        public decimal LocalCashAndAit => LocalCash + LocalAit;

        /// <summary>Match | Different | NotChecked</summary>
        public string Verdict
        {
            get
            {
                if (!KgdclAnswered || KgdclCount == null || KgdclAmount == null) return "NotChecked";

                // KGDCL's sum may be the cash only or the whole bill (cash + AIT paid at source): either is accepted
                var amountOk = KgdclAmount == LocalCash || KgdclAmount == LocalCashAndAit;
                return KgdclCount == LocalCount && amountOk ? "Match" : "Different";
            }
        }
    }
}
