using BillCollection.Services;

namespace BillCollection.Models.BGDCL
{
    // ---------------------------------------------------------------- what the screens and the service work with
    //
    // BGDCL's answers come in two shapes (see BGDCLResponseParser): the official document v01 (2022, with statusCode / content / txId)
    // (a JSON array / {"Message": ..., "TxID": ...}) and the envelope that the old application expected
    // ({"statusCode", "message", "content": ...}). Both are turned into the classes below.

    public class BGDCLEnvelope
    {
        public string? Timestamp { get; set; }
        public string? Status { get; set; }
        public string? StatusCode { get; set; }
        public string? Message { get; set; }
    }

    public class BGDCLListResponse<T> : BGDCLEnvelope
    {
        public List<T>? Content { get; set; }
    }

    /// <summary>Answer of a payment call: Content.TxId is BGDCL's transaction id (null = no payment was made).</summary>
    public class BGDCLPayResponse : BGDCLEnvelope
    {
        public BGDCLPayContent? Content { get; set; }
    }

    public class BGDCLPayContent
    {
        public string? TxId { get; set; }
    }

    // ---------------------------------------------------------------- bills

    /// <summary>nmCustCode/{code}/{mobile}. The document returns only Name, Current Total, Surcharge Amount, Last Payment Date, Is Govt.</summary>
    public class BGDCLNonMeteredBill
    {
        public string? Name { get; set; }
        public string? CurrentTotal { get; set; }
        public string? SurchargeAmount { get; set; }
        public string? LastPaymentDate { get; set; }
        public string? IsGovt { get; set; }
        public string? Category { get; set; }
        public string? Zone { get; set; }
        public string? BillingMonths { get; set; }

        public static BGDCLNonMeteredBill From(IReadOnlyDictionary<string, string> r) => new()
        {
            Name = BGDCLResponseParser.Get(r, "name", "customername"),
            CurrentTotal = BGDCLResponseParser.Get(r, "currenttotalsurchincl", "currenttotal", "totalbillamount"),
            SurchargeAmount = BGDCLResponseParser.Get(r, "surchargeamount", "surcharge"),
            LastPaymentDate = BGDCLResponseParser.Get(r, "lastpaymentdate"),
            IsGovt = BGDCLResponseParser.YesNo(BGDCLResponseParser.Get(r, "isgovt")),
            Category = BGDCLResponseParser.Get(r, "category"),
            Zone = BGDCLResponseParser.Get(r, "zone"),
            BillingMonths = BGDCLResponseParser.Get(r, "billingmonths")
        };
    }

    /// <summary>meteredCustomer/single and meteredPartial/single.</summary>
    public class BGDCLMeteredBill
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

        public static BGDCLMeteredBill From(IReadOnlyDictionary<string, string> r) => new()
        {
            Name = BGDCLResponseParser.Get(r, "customername", "name"),
            BillMonth = BGDCLResponseParser.Get(r, "billmonth"),
            BillYear = BGDCLResponseParser.Get(r, "billyear"),
            GasBill = BGDCLResponseParser.Get(r, "gasbill"),
            MeterCharge = BGDCLResponseParser.Get(r, "metercharge"),
            SurchargeAmount = BGDCLResponseParser.Get(r, "surcharge", "surchargeamount"),
            CurrentTotal = BGDCLResponseParser.Get(r, "totalbillamount", "currenttotal"),
            LastPaymentDate = BGDCLResponseParser.Get(r, "lastpaymentdate"),
            InstallmentNo = BGDCLResponseParser.Get(r, "installmentno"),
            InstallmentAmount = BGDCLResponseParser.Get(r, "installmentamount"),
            Category = BGDCLResponseParser.Get(r, "category"),
            Zone = BGDCLResponseParser.Get(r, "zone"),
            IsGovt = BGDCLResponseParser.YesNo(BGDCLResponseParser.Get(r, "isgovt"))
        };
    }

    /// <summary>demandNote/{code}/{mobile}/{demandNoteCode}</summary>
    public class BGDCLDemandNote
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

        public static BGDCLDemandNote From(IReadOnlyDictionary<string, string> r) => new()
        {
            Name = BGDCLResponseParser.Get(r, "name", "customername"),
            DemandNoteDetails = BGDCLResponseParser.Get(r, "demandnotedetails"),
            CurrentTotal = BGDCLResponseParser.Get(r, "totalamount", "currenttotal"),
            Status = BGDCLResponseParser.Get(r, "status"),
            LastDateOfPayment = BGDCLResponseParser.Get(r, "lastdateofpayment"),
            BankAccountType = BGDCLResponseParser.Get(r, "bankaccounttype"),
            Category = BGDCLResponseParser.Get(r, "category"),
            Zone = BGDCLResponseParser.Get(r, "zone"),
            IsGovt = BGDCLResponseParser.YesNo(BGDCLResponseParser.Get(r, "isgovt"))
        };
    }

    /// <summary>
    /// custWise: today's transactions of one customer; with several, BGDCL joins them with commas
    /// ("Transaction Number": "a, b", "Transaction Amount": "3024, 30225").
    /// bankWise: "Total No. of Transaction" and "Sum of Transaction" of a day.
    /// </summary>
    public class BGDCLReconcileRow
    {
        public string? NoOfTransaction { get; set; }
        public string? SumOfTransaction { get; set; }
        public string? TransactionNumber { get; set; }
        public string? TransactionAmount { get; set; }

        public static BGDCLReconcileRow From(IReadOnlyDictionary<string, string> r) => new()
        {
            NoOfTransaction = BGDCLResponseParser.Get(r, "totalnooftransaction"),
            SumOfTransaction = BGDCLResponseParser.Get(r, "sumoftransaction"),
            TransactionNumber = BGDCLResponseParser.Get(r, "transactionnumber"),
            TransactionAmount = BGDCLResponseParser.Get(r, "transactionamount")
        };
    }

    // ---------------------------------------------------------------- result of one call

    public class BGDCLApiResult<T> where T : BGDCLEnvelope
    {
        /// <summary>false = no HTTP answer at all (server down, time-out).</summary>
        public bool Reached { get; set; }

        public int HttpStatus { get; set; }
        public T? Data { get; set; }

        /// <summary>statusCode (envelope style only) and the message of the answer ("Message", "Messages", "message" or "Error").</summary>
        public string? StatusCode { get; set; }
        public string? Message { get; set; }
        public string? RawBody { get; set; }

        /// <summary>A payment call without a trustworthy answer: it may or may not have been booked at BGDCL.</summary>
        public bool OutcomeUnknown { get; set; }

        public bool IsHttpSuccess => Reached && HttpStatus >= 200 && HttpStatus < 300;

        /// <summary>One line for the screen.</summary>
        public string Describe() =>
            !Reached ? (Message ?? "BGDCL did not answer.")
            : IsHttpSuccess ? (Message ?? "OK")
            : $"Error Code:{StatusCode ?? HttpStatus.ToString()} Message:{Message ?? "no message"}";
    }

    public enum BGDCLMeteredPayMode
    {
        Cash,            // CA
        Chalan,          // CH
        PayOrder,        // PO
        Cheque,          // CQ
        ChequeChalan,    // CC
        ChequePayOrder   // PC
    }

    /// <summary>Everything a metered payment URL may need. Optional parts stay empty (they become empty URL segments, like the old system sent them).</summary>
    public class BGDCLMeteredPayInput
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
