using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BillCollection.Models.KGDCL
{
    /// <summary>A collected (or failed) KGDCL gas bill payment. Port of the old BillPaymentTxn table.</summary>
    [Table("KGDCLTransactions")]
    public class KGDCLTransaction
    {
        [Key] public int Id { get; set; }

        public int BranchId { get; set; }
        [MaxLength(4)] public string BranchCode { get; set; } = string.Empty;
        [MaxLength(100)] public string BankName { get; set; } = string.Empty;

        [MaxLength(20)] public string CustomerCode { get; set; } = string.Empty;
        [MaxLength(15)] public string CustomerMobile { get; set; } = string.Empty;
        [MaxLength(100)] public string CustomerName { get; set; } = string.Empty;

        [Column(TypeName = "date")] public DateTime PaymentDate { get; set; }

        /// <summary>The transaction id KGDCL answered with (txId). Empty / null = no confirmation.</summary>
        [MaxLength(25)] public string? TransactionID { get; set; }

        [Column(TypeName = "decimal(15,2)")] public decimal TotalCollection { get; set; }

        /// <summary>NM non-metered, MM metered, MP metered partial (installment), DN demand note.</summary>
        [MaxLength(2)] public string BillType { get; set; } = string.Empty;

        /// <summary>CA cash, CH cash + chalan, AD advance, PO pay order, CQ cheque, CC cheque + chalan, PC cheque + pay order.</summary>
        [MaxLength(2)] public string? PaymentType { get; set; }

        [MaxLength(200)] public string? ChequeDetails { get; set; }
        [MaxLength(10)] public string? ChequePaydate { get; set; }
        [MaxLength(15)] public string? LastPaymentDate { get; set; }
        [MaxLength(15)] public string? BillMonth { get; set; }
        [MaxLength(4)] public string? BillYear { get; set; }

        [Column(TypeName = "datetime2")] public DateTime BillCreatedOn { get; set; }
        [MaxLength(20)] public string? BillCreatedBy { get; set; }

        /// <summary>The exact relative URL that was sent to KGDCL.</summary>
        [MaxLength(500)] public string? RequestURL { get; set; }

        /// <summary>Success | Failed | Pending (outcome unknown)</summary>
        [MaxLength(10)] public string? TxnStatus { get; set; }
        [MaxLength(400)] public string? ResMessage { get; set; }

        [MaxLength(10)] public string? IsGovt { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? SurCharge { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? GasBill { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? MeteredCharge { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? AITAmount { get; set; }
        public int? InstallmentNo { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? InstallmentAmount { get; set; }

        [MaxLength(50)] public string? ChalanNo { get; set; }
        [MaxLength(10)] public string? ChalanDate { get; set; }
        [MaxLength(200)] public string? ChalanBank { get; set; }
        [MaxLength(200)] public string? ChalanBranch { get; set; }

        [MaxLength(50)] public string? PayOrderNo { get; set; }
        [MaxLength(10)] public string? PayOrderDate { get; set; }
        [MaxLength(200)] public string? PayOrderBank { get; set; }
        [MaxLength(200)] public string? PayOrderBranch { get; set; }
        [MaxLength(10)] public string? PayOrderAuthDate { get; set; }

        [MaxLength(100)] public string? Category { get; set; }
        [MaxLength(100)] public string? Zone { get; set; }
        [MaxLength(100)] public string? BillingMonths { get; set; }

        [MaxLength(100)] public string? DNoteDetails { get; set; }
        [MaxLength(100)] public string? DNoteStatus { get; set; }
        [MaxLength(100)] public string? DNoteLastPaydate { get; set; }
        [MaxLength(100)] public string? DNoteBankAccType { get; set; }
        [MaxLength(100)] public string? DNoteCode { get; set; }

        /// <summary>KGDCL's own time stamp of the payment.</summary>
        [Column(TypeName = "datetime")] public DateTime? PostDateTime { get; set; }

        /// <summary>Id in the old KGDCL application (set by the data import only).</summary>
        public int? LegacyId { get; set; }
    }

    /// <summary>
    /// A payment that is held until a cheque / pay order is cleared (old PendingBillsPayTxn table).
    /// The request is rebuilt from these fields when the payment is cleared; nothing is replayed from a URL.
    /// </summary>
    [Table("KGDCLPendingPayments")]
    public class KGDCLPendingPayment
    {
        [Key] public int Id { get; set; }

        public int BranchId { get; set; }
        [MaxLength(4)] public string BranchCode { get; set; } = string.Empty;
        [MaxLength(100)] public string BankName { get; set; } = string.Empty;

        [MaxLength(20)] public string CustomerCode { get; set; } = string.Empty;
        [MaxLength(15)] public string CustomerMobile { get; set; } = string.Empty;
        [MaxLength(100)] public string CustomerName { get; set; } = string.Empty;

        [Column(TypeName = "decimal(15,2)")] public decimal TotalCollection { get; set; }
        [MaxLength(2)] public string BillType { get; set; } = string.Empty;
        [MaxLength(2)] public string PaymentType { get; set; } = string.Empty;

        [MaxLength(200)] public string? ChequeDetails { get; set; }
        [MaxLength(10)] public string? ChequePaydate { get; set; }
        [MaxLength(15)] public string? LastPaymentDate { get; set; }
        [MaxLength(15)] public string? BillMonth { get; set; }
        [MaxLength(4)] public string? BillYear { get; set; }

        [Column(TypeName = "datetime2")] public DateTime BillCreatedOn { get; set; }
        [MaxLength(20)] public string? BillCreatedBy { get; set; }

        [MaxLength(500)] public string? RequestURL { get; set; }

        [MaxLength(10)] public string? IsGovt { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? SurCharge { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? GasBill { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? MeteredCharge { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? AITAmount { get; set; }
        public int? InstallmentNo { get; set; }
        [Column(TypeName = "decimal(12,2)")] public decimal? InstallmentAmount { get; set; }

        [MaxLength(50)] public string? ChalanNo { get; set; }
        [MaxLength(10)] public string? ChalanDate { get; set; }
        [MaxLength(200)] public string? ChalanBank { get; set; }
        [MaxLength(200)] public string? ChalanBranch { get; set; }

        [MaxLength(50)] public string? PayOrderNo { get; set; }
        [MaxLength(10)] public string? PayOrderDate { get; set; }
        [MaxLength(200)] public string? PayOrderBank { get; set; }
        [MaxLength(200)] public string? PayOrderBranch { get; set; }
        [MaxLength(10)] public string? PayOrderAuthDate { get; set; }

        [MaxLength(100)] public string? Category { get; set; }
        [MaxLength(100)] public string? Zone { get; set; }
        [MaxLength(100)] public string? BillingMonths { get; set; }

        [MaxLength(100)] public string? DNoteCode { get; set; }

        /// <summary>Pending | Cleared | Cancelled</summary>
        [MaxLength(20)] public string PendingStatus { get; set; } = "Pending";
        [Column(TypeName = "datetime2")] public DateTime? ClearedOn { get; set; }
        [MaxLength(20)] public string? ClearedBy { get; set; }

        /// <summary>The KGDCLTransactions row created when the payment was cleared.</summary>
        public int? ClearedTransactionId { get; set; }

        public int? LegacyId { get; set; }
    }

    /// <summary>Written BEFORE a payment is sent to KGDCL (what we were about to do) and completed afterwards.</summary>
    [Table("KGDCLTxnLogs")]
    public class KGDCLTxnLog
    {
        [Key] public int Id { get; set; }

        public int BranchId { get; set; }
        [MaxLength(4)] public string BranchCode { get; set; } = string.Empty;
        [MaxLength(20)] public string CustomerCode { get; set; } = string.Empty;
        [MaxLength(15)] public string CustomerMobile { get; set; } = string.Empty;
        [Column(TypeName = "decimal(15,2)")] public decimal TotalCollection { get; set; }
        [MaxLength(2)] public string BillType { get; set; } = string.Empty;
        [MaxLength(2)] public string? PaymentType { get; set; }
        [MaxLength(500)] public string? RequestURL { get; set; }

        [Column(TypeName = "datetime2")] public DateTime CreatedOn { get; set; }
        [MaxLength(20)] public string? CreatedBy { get; set; }

        /// <summary>Sent | Success | Failed | Unknown</summary>
        [MaxLength(20)] public string Outcome { get; set; } = "Sent";
        [MaxLength(400)] public string? ResponseText { get; set; }
        [MaxLength(25)] public string? TransactionID { get; set; }
    }
}
