using BillCollection.Models.KGDCL;

namespace BillCollection.Interfaces
{
    public interface IKGDCLReportService
    {
        /// <summary>Transactions of a date range (BillCreatedOn). branchId null = every branch (head office).</summary>
        Task<List<KGDCLTransaction>> GetTransactionsAsync(
            int? branchId, DateTime from, DateTime to, string? status, string? billType,
            CancellationToken cancellationToken = default);

        /// <summary>Deposit report of one branch and one day: successful bills grouped by KGDCL account, Tk 10 stamp per bill.</summary>
        Task<KGDCLDepositReport> GetDepositReportAsync(
            int branchId, DateTime date, CancellationToken cancellationToken = default);

        /// <summary>Branch-wise totals of a date range (head office).</summary>
        Task<List<KGDCLBranchSummary>> GetBranchSummaryAsync(
            DateTime from, DateTime to, CancellationToken cancellationToken = default);

        /// <summary>Our collections of one day against KGDCL's bankWise count and total.</summary>
        Task<KGDCLReconcileReport> ReconcileAsync(DateTime date, CancellationToken cancellationToken = default);
    }
}
