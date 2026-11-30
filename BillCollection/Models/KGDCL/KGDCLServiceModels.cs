using System.ComponentModel.DataAnnotations;

namespace BillCollection.Models.KGDCL
{
    /// <summary>A non-metered bill as shown on the screen (taken from KGDCL, or from the test accounts).</summary>
    public class KGDCLBillView
    {
        public string CustomerCode { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? Category { get; set; }
        public string? Zone { get; set; }
        public string? BillingMonths { get; set; }
        public string? SurchargeAmount { get; set; }
        public string? LastPaymentDate { get; set; }
        public string? IsGovt { get; set; }

        /// <summary>NM non-metered, MM metered (one month), MP metered installment, DN demand note.</summary>
        public string BillType { get; set; } = "NM";

        // metered (MM)
        public string? BillMonth { get; set; }
        public string? BillYear { get; set; }
        public decimal? GasBill { get; set; }
        public decimal? MeterCharge { get; set; }

        // installment (MP)
        public int? InstallmentNo { get; set; }
        public decimal? InstallmentAmount { get; set; }

        // demand note (DN)
        public string? DemandNoteCode { get; set; }
        public string? DemandNoteDetails { get; set; }
        public string? DemandNoteStatus { get; set; }

        /// <summary>The amount the customer has to pay ("Current Total (Surch Incl.)", "Total Bill Amount" or "Total Amount").</summary>
        public decimal CurrentTotal { get; set; }

        /// <summary>
        /// false = KGDCL answered "Customer Has No Dues." (the name is then not known): only an advance can be received.
        /// </summary>
        public bool HasDues { get; set; } = true;

        /// <summary>Set when a payment of this bill already exists in this system (shown as a warning).</summary>
        public string? Notice { get; set; }
    }

    public class KGDCLBillQuery
    {
        [Display(Name = "Bill Type")]
        [RegularExpression(@"^(NM|MM|MP|DN)$", ErrorMessage = "Please select a bill type.")]
        public string BillType { get; set; } = "NM";

        /// <summary>Only for a demand note (DN): every demand note has its own code.</summary>
        [Display(Name = "Demand Note Code")]
        [RegularExpression(@"^[A-Za-z0-9\-]{2,30}$", ErrorMessage = "Demand note code may contain letters, digits and '-' only.")]
        public string? DemandNoteCode { get; set; }

        [Required(ErrorMessage = "Customer code is required.")]
        [Display(Name = "Customer Code")]
        [RegularExpression(@"^[A-Za-z0-9\-]{3,20}$", ErrorMessage = "Customer code may contain letters, digits and '-' only (3 to 20 characters).")]
        public string CustomerCode { get; set; } = string.Empty;

        [Required(ErrorMessage = "Mobile no is required.")]
        [Display(Name = "Mobile No")]
        [RegularExpression(@"^\d{11}$", ErrorMessage = "Mobile no must contain 11 digits.")]
        public string MobileNo { get; set; } = string.Empty;
    }

    public enum KGDCLPayOutcome
    {
        Success,
        Failed,
        /// <summary>No trustworthy answer and the reconcile did not show the payment: it must be checked before anything else.</summary>
        Pending
    }

    public class KGDCLPayResult
    {
        public KGDCLPayOutcome Outcome { get; set; }
        public int TransactionRowId { get; set; }
        public string? TransactionId { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    public enum KGDCLResolveOutcome
    {
        /// <summary>KGDCL has the payment: the row is now Success with KGDCL's transaction id.</summary>
        Confirmed,
        /// <summary>KGDCL has no record of this payment (nothing was changed).</summary>
        NotBooked,
        /// <summary>KGDCL has no record of this payment and the row was marked Failed (the customer can be collected again).</summary>
        MarkedFailed,
        /// <summary>KGDCL could not be asked: nothing was changed.</summary>
        Unreachable,
        /// <summary>The payment is from an earlier day: KGDCL's customer reconcile covers the current day only. Nothing was changed.</summary>
        CannotVerify
    }

    public class KGDCLResolveResult
    {
        public KGDCLResolveOutcome Outcome { get; set; }
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>
    /// What a chalan (CH) or pay order (PO) payment needs besides the amount: the source tax (AIT) and the document of that tax.
    /// KGDCL's document: "the bank must collect necessary document of source tax payment".
    /// </summary>
    public class KGDCLPaymentExtras
    {
        public decimal? AitAmount { get; set; }

        public string? ChalanNo { get; set; }
        public DateTime? ChalanDate { get; set; }
        public string? ChalanBank { get; set; }
        public string? ChalanBranch { get; set; }

        public string? PayOrderNo { get; set; }
        public DateTime? PayOrderDate { get; set; }
        public string? PayOrderBank { get; set; }
        public string? PayOrderBranch { get; set; }
        public DateTime? PayOrderAuthDate { get; set; }

        // cheque (CQ, CC, PC): KGDCL's format of the details is "chequeNumber, BranchName, BankName"
        public string? ChequeNo { get; set; }
        public string? ChequeBranch { get; set; }
        public string? ChequeBank { get; set; }

        /// <summary>The day the customer handed in the cheque (KGDCL's "chequePayDate"): the amount payable is worked out as of this day.</summary>
        public DateTime? ChequeDate { get; set; }
    }

    /// <summary>The "Pay Bill" form. Dates arrive as yyyy-MM-dd (HTML date boxes), amounts as text.</summary>
    public class KGDCLPayForm
    {
        public string? BillType { get; set; }
        public string CustomerCode { get; set; } = string.Empty;
        public string MobileNo { get; set; } = string.Empty;
        public string? DemandNoteCode { get; set; }
        public string PayMode { get; set; } = string.Empty;
        public string ConfirmTotal { get; set; } = string.Empty;

        public string? AitAmount { get; set; }
        public string? ChalanNo { get; set; }
        public string? ChalanDate { get; set; }
        public string? ChalanBank { get; set; }
        public string? ChalanBranch { get; set; }
        public string? PayOrderNo { get; set; }
        public string? PayOrderDate { get; set; }
        public string? PayOrderBank { get; set; }
        public string? PayOrderBranch { get; set; }
        public string? PayOrderAuthDate { get; set; }

        public string? ChequeNo { get; set; }
        public string? ChequeBranch { get; set; }
        public string? ChequeBank { get; set; }
        public string? ChequeDate { get; set; }
    }

    public class KGDCLChequeResult
    {
        public int ChequeId { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}
