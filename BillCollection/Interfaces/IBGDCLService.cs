using BillCollection.Models.BGDCL;

namespace BillCollection.Interfaces
{
    public interface IBGDCLService
    {
        /// <summary>true = the built-in test customers are used instead of the real BGDCL API.</summary>
        bool IsMockMode { get; }

        /// <summary>Asks BGDCL for the non-metered bill of a customer and keeps it for the Pay click.</summary>
        Task<BGDCLBillView> QueryNonMeteredAsync(
            int branchId, string customerCode, string mobileNo, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Asks BGDCL for a bill of any kind: NM non-metered, MM metered (oldest month first), MP installment (oldest first),
        /// DN demand note (needs its code). The bill is kept for the Pay click.
        /// </summary>
        Task<BGDCLBillView> QueryBillAsync(
            int branchId, string billType, string customerCode, string mobileNo, string? demandNoteCode, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Pays the bill queried before. payMode: CA (cash, the amount must equal the bill) for every bill type;
        /// AD (advance, any amount, once a day) for non-metered customers only.
        /// Metered bills (MM) can also be paid with CH (cash + chalan of the source tax) or PO (cash + pay order of the source tax):
        /// confirmTotal is then the CASH and extras.AitAmount the tax; cash + AIT must equal the bill.
        /// </summary>
        Task<BGDCLPayResult> PayBillAsync(
            int branchId, string billType, string customerCode, string mobileNo, string? demandNoteCode,
            string payMode, decimal confirmTotal, string? username,
            CancellationToken cancellationToken = default,
            BGDCLPaymentExtras? extras = null);

        /// <summary>
        /// Pays the bill queried before. payMode: CA (cash - the amount must equal the bill) or AD (advance - any amount, once a day).
        /// </summary>
        Task<BGDCLPayResult> PayNonMeteredAsync(
            int branchId, string customerCode, string mobileNo, string payMode, decimal confirmTotal, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Takes a CHEQUE of the bill queried before and holds it. Nothing goes to BGDCL: its document says the bank uses the cheque
        /// API only AFTER the cheque has cleared (ClearChequeAsync). payMode: CQ (non-metered or metered), CC (metered, + chalan of the
        /// source tax), PC (metered, + pay order of the source tax). The cheque's date is the day the customer handed it in: the
        /// amount payable is worked out as of that day.
        /// </summary>
        Task<BGDCLChequeResult> ReceiveChequeAsync(
            int branchId, string billType, string customerCode, string mobileNo, string payMode, decimal confirmTotal,
            string? username, BGDCLPaymentExtras extras, CancellationToken cancellationToken = default);

        /// <summary>The cheque has cleared: the payment is sent to BGDCL now (same safeguards as every payment).</summary>
        Task<BGDCLPayResult> ClearChequeAsync(
            int branchId, int chequeId, string? username, CancellationToken cancellationToken = default);

        /// <summary>The cheque came back (dishonoured / returned): nothing was paid, the bill can be collected again.</summary>
        Task CancelChequeAsync(
            int branchId, int chequeId, string? username, CancellationToken cancellationToken = default);

        Task<List<BGDCLPendingPayment>> GetChequesAsync(
            int branchId, bool includeSettled, CancellationToken cancellationToken = default);

        /// <summary>
        /// Settles a Pending payment (no answer from BGDCL at the time). BGDCL is asked (custWise):
        /// if it has the payment the row becomes Success; if it has not and markFailedIfNotBooked is true the row becomes Failed.
        /// A payment is never declared Failed without BGDCL having been asked.
        /// </summary>
        Task<BGDCLResolveResult> ResolvePendingAsync(
            int branchId, int transactionRowId, bool markFailedIfNotBooked, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>All Pending payments of the branch, of every day.</summary>
        Task<List<BGDCLTransaction>> GetPendingListAsync(
            int branchId, CancellationToken cancellationToken = default);

        Task<List<BGDCLTransaction>> GetCollectionListAsync(
            int branchId, DateTime date, CancellationToken cancellationToken = default);

        Task<BGDCLTransaction?> GetTransactionAsync(
            int branchId, int transactionRowId, CancellationToken cancellationToken = default);
    }
}
