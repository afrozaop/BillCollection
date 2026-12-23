namespace BillCollection.Models.BGDCL
{
    /// <summary>One line of the deposit report: all successful bills of one BGDCL account of the day.</summary>
    public class BGDCLDepositLine
    {
        public string Account { get; set; } = string.Empty;
        public int BillCount { get; set; }
        public decimal TotalCollection { get; set; }

        /// <summary>Revenue stamp: Tk 10 for every bill, to be deducted from the BGDCL account after the deposit.</summary>
        public decimal RevStamp { get; set; }
    }

    public class BGDCLDepositReport
    {
        public DateTime Date { get; set; }
        public string BranchCode { get; set; } = string.Empty;
        public string BranchName { get; set; } = string.Empty;
        public List<BGDCLDepositLine> Lines { get; set; } = new();

        public int BillCount => Lines.Sum(x => x.BillCount);
        public decimal TotalCollection => Lines.Sum(x => x.TotalCollection);
        public decimal RevStamp => Lines.Sum(x => x.RevStamp);
    }

    /// <summary>Head office view: one line per branch.</summary>
    public class BGDCLBranchSummary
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

    public class BGDCLReconcileReport
    {
        public DateTime Date { get; set; }

        /// <summary>Our successful payments of the day, all branches.</summary>
        public int LocalCount { get; set; }
        public decimal LocalCash { get; set; }
        public decimal LocalAit { get; set; }
        public int PendingCount { get; set; }
        public List<BGDCLBranchSummary> Branches { get; set; } = new();

        /// <summary>false = BGDCL was not asked (test mode) or did not answer.</summary>
        public bool BgdclAnswered { get; set; }
        public int? BgdclCount { get; set; }
        public decimal? BgdclAmount { get; set; }

        /// <summary>What was wrong / why BGDCL could not be asked.</summary>
        public string? Message { get; set; }
        public bool IsMockMode { get; set; }

        public decimal LocalCashAndAit => LocalCash + LocalAit;

        /// <summary>Match | Different | NotChecked</summary>
        public string Verdict
        {
            get
            {
                if (!BgdclAnswered || BgdclCount == null || BgdclAmount == null) return "NotChecked";

                // BGDCL's sum may be the cash only or the whole bill (cash + AIT paid at source): either is accepted
                var amountOk = BgdclAmount == LocalCash || BgdclAmount == LocalCashAndAit;
                return BgdclCount == LocalCount && amountOk ? "Match" : "Different";
            }
        }
    }
}
