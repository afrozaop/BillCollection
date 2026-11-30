using BillCollection.Services;

namespace BillCollection.Models.KGDCL
{
    // ---------------------------------------------------------------- what the screens and the service work with
    //
    // KGDCL's answers come in two shapes (see KGDCLResponseParser): the official document v1.3.0
    // (a JSON array / {"Message": ..., "TxID": ...}) and the envelope that the old application expected
    // ({"statusCode", "message", "content": ...}). Both are turned into the classes below.

    public class KGDCLEnvelope
    {
        public string? Timestamp { get; set; }
        public string? Status { get; set; }
        public string? StatusCode { get; set; }
        public string? Message { get; set; }
    }

    public class KGDCLListResponse<T> : KGDCLEnvelope
    {
        public List<T>? Content { get; set; }
    }

    /// <summary>Answer of a payment call: Content.TxId is KGDCL's transaction id (null = no payment was made).</summary>
    public class KGDCLPayResponse : KGDCLEnvelope
    {
        public KGDCLPayContent? Content { get; set; }
    }

    public class KGDCLPayContent
    {
        public string? TxId { get; set; }
    }

    // ---------------------------------------------------------------- bills

    /// <summary>nmCustCode/{code}/{mobile}. The document returns only Name, Current Total, Surcharge Amount, Last Payment Date, Is Govt.</summary>
    public class KGDCLNonMeteredBill
    {
        public string? Name { get; set; }
        public string? CurrentTotal { get; set; }
        public string? SurchargeAmount { get; set; }
        public string? LastPaymentDate { get; set; }
        public string? IsGovt { get; set; }
        public string? Category { get; set; }
        public string? Zone { get; set; }
        public string? BillingMonths { get; set; }

        public static KGDCLNonMeteredBill From(IReadOnlyDictionary<string, string> r) => new()
        {
            Name = KGDCLResponseParser.Get(r, "name", "customername"),
            CurrentTotal = KGDCLResponseParser.Get(r, "currenttotalsurchincl", "currenttotal", "totalbillamount"),
            SurchargeAmount = KGDCLResponseParser.Get(r, "surchargeamount", "surcharge"),
            LastPaymentDate = KGDCLResponseParser.Get(r, "lastpaymentdate"),
            IsGovt = KGDCLResponseParser.Get(r, "isgovt"),
            Category = KGDCLResponseParser.Get(r, "category"),
            Zone = KGDCLResponseParser.Get(r, "zone"),
            BillingMonths = KGDCLResponseParser.Get(r, "billingmonths")
        };
    }

    /// <summary>meteredCustomer/single and meteredPartial/single.</summary>
    public class KGDCLMeteredBill
    {
        public string? Name { get; set; }
        public string? BillMonth { get; set; }
        public string? BillYear { get; set; }
        public string? GasBill { get; set; }
        public string? MeterCharge { get; set; }
        public string? SurchargeAmount { get; set; }
        public string? CurrentTotal { get; set; }
        public string? LastPaymentDate { get; set; }
        public string? InstallmentNo { get; set; }
        public string? InstallmentAmount { get; set; }
        public string? Category { get; set; }
        public string? Zone { get; set; }
        public string? IsGovt { get; set; }

        public static KGDCLMeteredBill From(IReadOnlyDictionary<string, string> r) => new()
        {
            Name = KGDCLResponseParser.Get(r, "customername", "name"),
            BillMonth = KGDCLResponseParser.Get(r, "billmonth"),
            BillYear = KGDCLResponseParser.Get(r, "billyear"),
            GasBill = KGDCLResponseParser.Get(r, "gasbill"),
            MeterCharge = KGDCLResponseParser.Get(r, "metercharge"),
            SurchargeAmount = KGDCLResponseParser.Get(r, "surcharge", "surchargeamount"),
            CurrentTotal = KGDCLResponseParser.Get(r, "totalbillamount", "currenttotal"),
            LastPaymentDate = KGDCLResponseParser.Get(r, "lastpaymentdate"),
            InstallmentNo = KGDCLResponseParser.Get(r, "installmentno"),
            InstallmentAmount = KGDCLResponseParser.Get(r, "installmentamount"),
            Category = KGDCLResponseParser.Get(r, "category"),
            Zone = KGDCLResponseParser.Get(r, "zone"),
            IsGovt = KGDCLResponseParser.Get(r, "isgovt")
        };
    }

    /// <summary>demandNote/{code}/{mobile}/{demandNoteCode}</summary>
    public class KGDCLDemandNote
    {
        public string? Name { get; set; }
        public string? DemandNoteDetails { get; set; }
        public string? CurrentTotal { get; set; }
        public string? Status { get; set; }
        public string? LastDateOfPayment { get; set; }
        public string? BankAccountType { get; set; }
        public string? Category { get; set; }
        public string? Zone { get; set; }
        public string? IsGovt { get; set; }

        public static KGDCLDemandNote From(IReadOnlyDictionary<string, string> r) => new()
        {
            Name = KGDCLResponseParser.Get(r, "name", "customername"),
            DemandNoteDetails = KGDCLResponseParser.Get(r, "demandnotedetails"),
            CurrentTotal = KGDCLResponseParser.Get(r, "totalamount", "currenttotal"),
            Status = KGDCLResponseParser.Get(r, "status"),
            LastDateOfPayment = KGDCLResponseParser.Get(r, "lastdateofpayment"),
            BankAccountType = KGDCLResponseParser.Get(r, "bankaccounttype"),
            Category = KGDCLResponseParser.Get(r, "category"),
            Zone = KGDCLResponseParser.Get(r, "zone"),
            IsGovt = KGDCLResponseParser.Get(r, "isgovt")
        };
    }

    /// <summary>
    /// custWise: today's transactions of one customer; with several, KGDCL joins them with commas
    /// ("Transaction Number": "a, b", "Transaction Amount": "3024, 30225").
    /// bankWise: "Total No. of Transaction" and "Sum of Transaction" of a day.
    /// </summary>
    public class KGDCLReconcileRow
    {
        public string? NoOfTransaction { get; set; }
        public string? SumOfTransaction { get; set; }
        public string? TransactionNumber { get; set; }
        public string? TransactionAmount { get; set; }

        public static KGDCLReconcileRow From(IReadOnlyDictionary<string, string> r) => new()
        {
            NoOfTransaction = KGDCLResponseParser.Get(r, "totalnooftransaction"),
            SumOfTransaction = KGDCLResponseParser.Get(r, "sumoftransaction"),
            TransactionNumber = KGDCLResponseParser.Get(r, "transactionnumber"),
            TransactionAmount = KGDCLResponseParser.Get(r, "transactionamount")
        };
    }

    // ---------------------------------------------------------------- result of one call

    public class KGDCLApiResult<T> where T : KGDCLEnvelope
    {
        /// <summary>false = no HTTP answer at all (server down, time-out).</summary>
        public bool Reached { get; set; }

        public int HttpStatus { get; set; }
        public T? Data { get; set; }

        /// <summary>statusCode (envelope style only) and the message of the answer ("Message", "Messages", "message" or "Error").</summary>
        public string? StatusCode { get; set; }
        public string? Message { get; set; }
        public string? RawBody { get; set; }

        /// <summary>A payment call without a trustworthy answer: it may or may not have been booked at KGDCL.</summary>
        public bool OutcomeUnknown { get; set; }

        public bool IsHttpSuccess => Reached && HttpStatus >= 200 && HttpStatus < 300;

        /// <summary>One line for the screen.</summary>
        public string Describe() =>
            !Reached ? (Message ?? "KGDCL did not answer.")
            : IsHttpSuccess ? (Message ?? "OK")
            : $"Error Code:{StatusCode ?? HttpStatus.ToString()} Message:{Message ?? "no message"}";
    }

    public enum KGDCLMeteredPayMode
    {
        Cash,            // CA
        Chalan,          // CH
        PayOrder,        // PO
        Cheque,          // CQ
        ChequeChalan,    // CC
        ChequePayOrder   // PC
    }

    /// <summary>Everything a metered payment URL may need. Optional parts stay empty (they become empty URL segments, like the old system sent them).</summary>
    public class KGDCLMeteredPayInput
    {
        public string Bank { get; set; } = string.Empty;
        public string BranchLabel { get; set; } = string.Empty;
        public string CustomerCode { get; set; } = string.Empty;
        public string Mobile { get; set; } = string.Empty;
        public string BillYear { get; set; } = string.Empty;
        public string BillMonth { get; set; } = string.Empty;     // "October" or 10
        public decimal Amount { get; set; }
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

        public DateTime? ChequeDate { get; set; }
        public string? ChequeDetails { get; set; }
    }
}
