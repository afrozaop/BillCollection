using BillCollection.Models.KGDCL;

namespace BillCollection.Interfaces
{
    public interface IKGDCLService
    {
        /// <summary>true = the built-in test customers are used instead of the real KGDCL API.</summary>
        bool IsMockMode { get; }

        /// <summary>Asks KGDCL for the non-metered bill of a customer and keeps it for the Pay click.</summary>
        Task<KGDCLBillView> QueryNonMeteredAsync(
            int branchId, string customerCode, string mobileNo, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Asks KGDCL for a bill of any kind: NM non-metered, MM metered (oldest month first), MP installment (oldest first),
        /// DN demand note (needs its code). The bill is kept for the Pay click.
        /// </summary>
        Task<KGDCLBillView> QueryBillAsync(
            int branchId, string billType, string customerCode, string mobileNo, string? demandNoteCode, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Pays the bill queried before. payMode: CA (cash, the amount must equal the bill) for every bill type;
        /// AD (advance, any amount, once a day) for non-metered customers only.
        /// Metered bills (MM) can also be paid with CH (cash + chalan of the source tax) or PO (cash + pay order of the source tax):
        /// confirmTotal is then the CASH and extras.AitAmount the tax; cash + AIT must equal the bill.
        /// </summary>
        Task<KGDCLPayResult> PayBillAsync(
            int branchId, string billType, string customerCode, string mobileNo, string? demandNoteCode,
            string payMode, decimal confirmTotal, string? username,
            CancellationToken cancellationToken = default,
            KGDCLPaymentExtras? extras = null);

        /// <summary>
        /// Pays the bill queried before. payMode: CA (cash - the amount must equal the bill) or AD (advance - any amount, once a day).
        /// </summary>
        Task<KGDCLPayResult> PayNonMeteredAsync(
            int branchId, string customerCode, string mobileNo, string payMode, decimal confirmTotal, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Takes a CHEQUE of the bill queried before and holds it. Nothing goes to KGDCL: its document says the bank uses the cheque
        /// API only AFTER the cheque has cleared (ClearChequeAsync). payMode: CQ (non-metered or metered), CC (metered, + chalan of the
        /// source tax), PC (metered, + pay order of the source tax). The cheque's date is the day the customer handed it in: the
        /// amount payable is worked out as of that day.
        /// </summary>
        Task<KGDCLChequeResult> ReceiveChequeAsync(
            int branchId, string billType, string customerCode, string mobileNo, string payMode, decimal confirmTotal,
            string? username, KGDCLPaymentExtras extras, CancellationToken cancellationToken = default);

        /// <summary>The cheque has cleared: the payment is sent to KGDCL now (same safeguards as every payment).</summary>
        Task<KGDCLPayResult> ClearChequeAsync(
            int branchId, int chequeId, string? username, CancellationToken cancellationToken = default);

        /// <summary>The cheque came back (dishonoured / returned): nothing was paid, the bill can be collected again.</summary>
        Task CancelChequeAsync(
            int branchId, int chequeId, string? username, CancellationToken cancellationToken = default);

        Task<List<KGDCLPendingPayment>> GetChequesAsync(
            int branchId, bool includeSettled, CancellationToken cancellationToken = default);

        /// <summary>
        /// Settles a Pending payment (no answer from KGDCL at the time). KGDCL is asked (custWise):
        /// if it has the payment the row becomes Success; if it has not and markFailedIfNotBooked is true the row becomes Failed.
        /// A payment is never declared Failed without KGDCL having been asked.
        /// </summary>
        Task<KGDCLResolveResult> ResolvePendingAsync(
            int branchId, int transactionRowId, bool markFailedIfNotBooked, string? username,
            CancellationToken cancellationToken = default);

        /// <summary>All Pending payments of the branch, of every day.</summary>
        Task<List<KGDCLTransaction>> GetPendingListAsync(
            int branchId, CancellationToken cancellationToken = default);

        Task<List<KGDCLTransaction>> GetCollectionListAsync(
            int branchId, DateTime date, CancellationToken cancellationToken = default);

        Task<KGDCLTransaction?> GetTransactionAsync(
            int branchId, int transactionRowId, CancellationToken cancellationToken = default);
    }
}
