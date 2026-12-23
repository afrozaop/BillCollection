using BillCollection.Models.BGDCL;

namespace BillCollection.Interfaces
{
    public interface IBGDCLReportService
    {
        /// <summary>Transactions of a date range (BillCreatedOn). branchId null = every branch (head office).</summary>
        Task<List<BGDCLTransaction>> GetTransactionsAsync(
            int? branchId, DateTime from, DateTime to, string? status, string? billType,
            CancellationToken cancellationToken = default);

        /// <summary>Deposit report of one branch and one day: successful bills grouped by BGDCL account, Tk 10 stamp per bill.</summary>
        Task<BGDCLDepositReport> GetDepositReportAsync(
            int branchId, DateTime date, CancellationToken cancellationToken = default);

        /// <summary>Branch-wise totals of a date range (head office).</summary>
        Task<List<BGDCLBranchSummary>> GetBranchSummaryAsync(
            DateTime from, DateTime to, CancellationToken cancellationToken = default);

        /// <summary>Our collections of one day against BGDCL's bankWise count and total.</summary>
        Task<BGDCLReconcileReport> ReconcileAsync(DateTime date, CancellationToken cancellationToken = default);
    }
}
