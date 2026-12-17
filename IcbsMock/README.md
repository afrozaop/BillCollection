# IcbsMock - local ICBS / BREB e-Payment API simulator (+ KGDCL gas API simulator)

Test tool for the BillCollection BREB integration while the real BREB access
(credentials, VPN, IP whitelisting) is not available yet.

* Follows **API Specification v1.5 (14-Aug-2025)**: endpoints, request fields, response bodies,
  status codes (200/202/400/401/404/500) and messages.
* Things the document does not define are marked `ASSUMPTION` in `Program.cs` (see list below).
* It is a **simulator, not BREB**. When real access arrives, repeat the scenarios below against
  BREB's test environment and compare.

## Run

```
cd IcbsMock
dotnet run
```

The simulator always listens on **http://localhost:5099** (Visual Studio / `ASPNETCORE_URLS` /
launchSettings cannot change it). Another port: `dotnet run -- --Mock:Port=6000`.

The console prints the API key, username, password and the test accounts.

Visual Studio: open `IcbsMock.csproj` in its own window and press `Ctrl + F5`.

## Point BillCollection at it

Put this in `appsettings.Development.json` (already git-ignored) - do NOT touch the live values
in `appsettings.json`:

```json
{
  "BREB": {
    "BaseUrl": "http://localhost:5099/",
    "ApiKey": "MOCK-API-KEY",
    "Username": "bkb_mock",
    "Password": "mock-pass-123",
    "UseMock": false,
    "PayerTypeId": 6,
    "AutoAcknowledge": false
  }
}
```

* The simulator requires `BranchRoutingNo` for bank payer types, so every branch you test with
  needs a `RoutingNumber` in the `Branches` table.
* The real API is HTTPS only; the simulator uses plain http on localhost. The client accepts any BaseUrl.

## Test accounts (BillType 50 = Electricity Bill)

| SMS account                      | Result of /billinginfo                    |
|----------------------------------|-------------------------------------------|
| 1010032036503                    | 200, Normal, 328.00, VAT 16               |
| 1010032036504                    | 200, LPC, 345.00, VAT 17                  |
| 1010032036505                    | 202.1 Bill already paid                   |
| 1010032036506                    | 202.4 LPC date is over                    |
| 1010032036507                    | 200, Normal, 1500.00, VAT 75              |
| 1010032036510 ... 1010032036539  | 30 more Normal bills, 215.00 to 7000.00 (VAT = 5 %) |
| 2020000000001                    | BillType 20 (Demand Note), 5000.00        |
| anything else                    | 404.1 Billing information not found       |

`GET /_mock/bills` lists every account the simulator currently knows.
A bill that has been paid (acknowledged) answers 202.1 afterwards; `/_mock/reset` makes all bills payable again.

### Your own demo accounts: `demo-bills.json`

Edit `IcbsMock/demo-bills.json` (a JSON array) - no code change needed. The file is read at start-up and
again on every `/_mock/reset`, so after editing it just open `http://localhost:<port>/_mock/reset`.

```json
[
  { "SmsAccountNo": "1010032036601", "Amount": 450 },
  { "SmsAccountNo": "1010032036602", "Amount": 1200, "DueType": "LPC", "Vat": 60 },
  { "SmsAccountNo": "1010032036603", "Amount": 3300, "BillMonth": "Oct-2026" }
]
```

| Field          | Required | Default |
|----------------|----------|---------|
| SmsAccountNo   | yes      | -       |
| Amount         | yes      | -       |
| BillType       | no       | 50 (10, 19, 20, 30, 50 allowed) |
| DueType        | no       | Normal  (or LPC) |
| BillMonth      | no       | last month, e.g. Oct-2026 |
| Vat            | no       | 5 % of Amount, rounded |
| Paid           | no       | false (true = answers 202.1) |
| LpcOver        | no       | false (true = answers 202.4) |

An entry with the same account and BillType as a built-in bill replaces it. A broken file is ignored
and the reason is printed in the console / returned by `/_mock/reset`.

## Admin / fault-injection endpoints (GET or POST)

| URL | What it does |
|-----|--------------|
| `/_mock/state` | Dump of all references, statuses, login count, armed faults |
| `/_mock/reset` | Back to the initial data (re-reads `demo-bills.json`) and the original API password |
| `/_mock/bills` | All accounts the simulator knows |
| `/_mock/expire-ack` | Closes the acknowledgement window of all submitted payments (`?refNo=` for one) |
| `/_mock/resolve-disputes` | Simulates BREB staff: dispute 5 -> Paid Acknowledged (50), dispute 10 -> Reset (8) |
| `/_mock/revoke-access-tokens` | Invalidates access tokens (refresh tokens stay valid) |
| `/_mock/fault?endpoint=E&mode=M&when=W&count=N&delay=S` | One-shot failure. E = billinginfo, paymentsubmit, paymentacknowledgment, paymentstatus, dispute, reportdetail, reportsummary. M = `timeout`, `http500`, `garbage` (HTML error page). W = `before` (not processed) or `after` (processed, but the caller never learns) |
| `/_mock/config?alwaysHttp200=true&ackMinutes=5&lockMinutes=5` | HTTP 200 for everything / change the windows |

## Scenarios worth running through the BillCollection screens

1. **Normal**: query 1010032036503 -> Pay Bill -> Acknowledge -> status Success.
2. **Missed acknowledgement window**: Pay Bill, call `/_mock/expire-ack`, press Acknowledge
   -> "Acknowledgement time is over", status Pending -> Reconcile Report -> *Dispute: Acknowledge*
   -> call `/_mock/resolve-disputes` -> *Check & Sync* -> Success.
3. **Submit timeout** (BillCollection `TimeoutSeconds` is 60): call
   `/_mock/fault?endpoint=paymentsubmit&mode=timeout&when=after&delay=70`, then Pay Bill
   -> "No confirmation received", status Pending -> *Check & Sync* -> BREB says Waiting (30) -> Acknowledge.
4. **Submit rejected**: query a bill, change nothing, query the same bill as another user -> 202.3;
   or pay a bill twice -> 202.2 / 202.1 messages appear in the red banner.
5. **Token handling**: `/_mock/revoke-access-tokens` in the middle of work - the next call must
   still succeed (client renews with the refresh token; `/_mock/state` shows `authCount` unchanged).
6. **API password** (admin screen *BREB API Password*): change it, then run a Bill Query - the application logs in with the
   new password. Simulate a lost answer with `/_mock/fault?endpoint=changepassword&mode=timeout&when=after&delay=70`:
   the screen says the password MAY have been changed; *Test connection* fails, *Store password only* + *Test connection* recovers.
   After a simulator restart or `/_mock/reset` the simulator knows the original password again - use
   *Use appsettings.json password* on the screen (or *Store password only*).
7. **BREB unreachable**: stop the simulator -> friendly "unreachable ... VPN" message.

## ASSUMPTIONS (not defined by the specification)

* The same payer querying the same bill again gets the same `RefNo` and the lock is renewed;
  another payer gets 202.3.
* Only username/password logins count towards `AuthenticationLimit`, not refresh-token logins.
* Acknowledging something that was never submitted -> 404.1.
* `Dispute`: an invalid `DisputeType` -> 400.2; dispute while the acknowledgement window is still
  open -> 202.4 "Bill Payment is in progress"; dispute on a payment of an earlier date -> 400.2.
* `report/detail` with `CollectionStatus` 30 also lists disputed bills (Message: "Submitted for Dispute").
* Date parameters must be `yyyy-MM-dd`, otherwise 400.2.
* HTTP status code equals the `Status` in the body (use `alwaysHttp200` to test the other style).


---

# KGDCL (Karnaphuli Gas) API simulator

The same process also answers the KGDCL bill collection API (file `Kgdcl.cs`) in **two styles**:

| Style | What it follows |
|-------|-----------------|
| `doc` (default) | The OFFICIAL document **KGDCL API v1.3.0** (BUET IICT): a bill is a JSON array, every refusal is **HTTP 200 + `{"Message": "..."}`**, a payment is `{"Message": ..., "TxID": ...}`, 401 is `{"Error": ...}`, **an advance only when nothing is due**, `custWise` = today's transactions joined with commas |
| `envelope` | What the OLD KGDCL application expected: `{"timestamp", "status", "statusCode", "message", "content": ...}` (errors with HTTP 4xx), an advance is accepted even with a bill due, `custWise` = the latest payment |

Which one the live KGDCL server uses is not known; the application understands both. Switch while it runs:
`http://localhost:5099/_mock/kgdcl/style?mode=doc`  or  `...?mode=envelope`  (the console shows the current style; `/_mock/kgdcl` too).

`appsettings.Development.json` of BillCollection (git-ignored):

```json
"KGDCL": {
  "BaseUrl": "http://localhost:5099/karnaphuliapp/api/customerBill/",
  "ReconUrl": "http://localhost:5099/karnaphuliapp/api/reconcile/",
  "UserId": "kgdcl_mock",
  "Password": "kgdcl-pass-123",
  "BankName": "Krishi",
  "TimeoutSeconds": 60,
  "UseMock": false
}
```

| Customer code / mobile        | Bill (non-metered) |
|-------------------------------|--------------------|
| 2001NM-117895 / 01820421851   | 20000.00           |
| 2001NM-100002 / 01711111112   | 1250.00            |
| 2001NM-100003 / 01711111113   | 3400.50 (surcharge 25.50, govt)  |
| 2001NM-100004 / 01711111114   | 780.00             |
| 2001NM-100005 / 01711111115   | 15500.00           |
| 2001NM-100006 / 01711111116   | **no dues** (advance only) |
| 2001NM-100007 / 01711111117   | 500.00             |
| 2001NM-100008 / 01711111118   | 600.00             |
| 2001NM-100009 / 01711111119   | 700.00             |
| 2001NM-100010 / 01711111110   | 800.00             |
| 2001NM-100011 / 01711111121   | **no dues** (advance only) |

A paid bill becomes "no dues": `doc` answers `{"Message": "Customer Has No Dues."}`, `envelope` answers 400 "Bill already paid".
`/_mock/reset` makes every bill payable again, forgets all payments and faults (the style stays).

| URL | What it does |
|-----|--------------|
| `/_mock/kgdcl` | Style, customers (paid / dues), booked payments, armed faults |
| `/_mock/kgdcl/style?mode=doc\|envelope` | Switch the style |
| `/_mock/kgdcl/fault?endpoint=E&mode=M&when=W&delay=S` | One-shot failure. E = `pay`, `bill`, `recon`. M = `timeout`, `body500` (document: HTTP 500; envelope: HTTP 200 with statusCode 500 inside), `reject` (document: HTTP 200 "We Are Unable to Process Your Bill..."; envelope: 400), `http503`, `empty200` (HTTP 200, empty body), `garbage` (HTML error page). W = `before` (not booked) or `after` (booked, the caller never learns) |

Scenarios worth running on the KGDCL screens (style `doc`):

1. **Normal**: `2001NM-117895` / `01820421851`, Pay Mode CA. Success + a 14-digit Transaction ID. Ask again: the customer now has **no dues** (only an advance can be received).
2. **Advance** (needs NO dues): `2001NM-100006` / `01711111116`, Pay Mode AD, type the amount. A second advance the same day is refused. On a customer WITH a bill (`2001NM-100002`) KGDCL refuses the advance: "Customer Must Have to Pay Previous Bill First."
3. **KGDCL booked it but the answer was lost**: `.../fault?endpoint=pay&mode=timeout&when=after&delay=70`, then CA on `2001NM-100003`. The reconcile finds it: Success with KGDCL's own id; `/_mock/kgdcl` shows ONE payment.
4. **Not booked, no answer**: `...&mode=timeout&when=before&delay=70` -> **Pending**, nothing is sent again, the customer is blocked until it is settled with **Check with KGDCL** / **Mark Failed** (same day only: KGDCL's customer reconcile shows today's transactions).
5. **Refused**: `...endpoint=pay&mode=reject&when=before` -> Failed with KGDCL's words.
6. Run 1-5 again in the `envelope` style.

## Metered, installment and demand note (document sections 2 and 3)

| Kind | Customer code / mobile | What is there |
|------|------------------------|---------------|
| Metered (MM) | 2003IN-100296 / 01711100296 | SONALI METAL: 3 months due (January, February, March of last year): the OLDEST is returned and must be paid first |
| Metered (MM) | 2003IN-100297 / 01711100297 | one month (May) |
| Installment (MP) | 2001CN-100819 / 01919361266 | 3 installments of 1,533,104; the third has a surcharge of 100 (total 1,533,204) |
| Installment (MP) | 2001CN-100820 / 01919361267 | one installment of 50,000 |
| Demand note (DN) | 2001CM-100770 / 01819393633 | DN112250 (1,400, Disconnection Fee...) and DN112251 (900, Reconnection Fee) |
| Demand note (DN) | 2001CM-100771 / 01819393634 | DN200001 (500) |

Rules followed from the document: the oldest month / installment first ("Clear Previous Month Bill First", "Clear Previous Installment First"),
"Customer Already Paid the Bill for bill month 1, Bill Year ...", "Incorrect Bill Amount, Please Recheck.", "Demand Note Code not Available.",
"This Demand Note is Already Paid.", "All Demand Notes are paid.".
ASSUMPTION (the document is not clear): an installment is paid with its TOTAL (installment amount + surcharge).

Scenarios on the screen (Bill Type = Metered / Metered Installment / Demand Note): query, pay (cash), ask again - the next month / installment appears;
the demand note needs its code. `/_mock/kgdcl` shows what is still unpaid.

## Chalan and pay order with source tax (AIT) - metered bills (document 2.3 and 2.4)

`singleWithChalan` and `singleWithPayorder`: the URL carries `billAmount` (the CASH) and `aitAmount`; **cash + AIT must equal the bill**
(the document: 60000 + 5379 = 65379), otherwise "Incorrect Bill Amount, Please Recheck." The dates must be dd-mm-yyyy ("Invalid Date Format." otherwise).
KGDCL books the cash (`billAmount`); the application also accepts cash + AIT in the reconcile, because the document does not say which one KGDCL records.

| Customer code / mobile        | Bills |
|-------------------------------|-------|
| 2003IN-100298 / 01711100298   | June 50,500 and July 40,500 (use these for Chalan / Pay Order) |
| 2003IN-100299 / 01711100299   | August 20,500 |

On the screen (Bill Type = Metered): Pay Mode **CH** or **PO**, type the AIT: the cash (Total - AIT) is filled in; fill in the chalan / pay order details.
Example: June 50,500, AIT 5,050 -> cash 45,450. Pay order: the authorized date can not be before the pay order date; dates can not be in the future.

## Cheques (document 1.4, 2.5, 2.6, 2.7)

`nmBillPayByCheque`, `billPayByCheque/single`, `.../singleWithChalan`, `.../singleWithPayorder`: the URL ends with `chequePayDate` (dd-mm-yyyy) and
`chequeDetails` ("chequeNumber, BranchName, BankName"). The document says the bank uses these AFTER the cheque has cleared, and that
`chequePayDate` is the day the customer paid (handed the cheque in): the amount payable is worked out as of that day. The simulator checks the dates
and the amount like a normal payment; the cheque details are not checked.

How the application works with them: a cheque is **taken** (Pay Mode CQ / CC / PC) and **held** - nothing goes to KGDCL. Under **Pending Cheques**:
**Cheque cleared: Pay to KGDCL** sends the payment; **Cheque returned: Cancel** drops it. Scenarios:

1. Non-metered: `2001NM-100002` / `01711111112`, CQ, cheque no / branch / bank, date = a day before today. It is held; the same bill can not be collected another way.
2. Pending Cheques -> **Cheque cleared**: the payment goes with the cheque date and details; Success page shows the cheque.
3. Metered with AIT: `2003IN-100296` CQ, `2003IN-100297` CC (cheque + chalan), `2003IN-100298` PC (cheque + pay order).
4. **KGDCL refuses** the cleared cheque (the bill was paid meanwhile, for example by cash at another bank): the cheque stays held, read the message, cancel it.
5. **No answer** when it clears: `.../_mock/kgdcl/fault?endpoint=pay&mode=timeout&when=after&delay=70` -> the reconcile confirms it; `...when=before...` -> a Pending PAYMENT (settle it with Check with KGDCL) and the cheque is Cleared.

## KGDCL: more test data (added)

Open `http://localhost:5099/_mock/kgdcl/customers` to see EVERY KGDCL test customer in one readable page
(filter: `?type=nm`, `?type=mm`, `?type=mp`, `?type=dn`). `/_mock/reset` brings all data back to the start.

| Type | Codes | What is inside |
|---|---|---|
| Non-metered NM | 2001NM-200001 .. 200060 (mobile 0172220 + 4 digit number, e.g. 01722200007) | every 10th has NO dues; some decimal amounts, surcharge, govt |
| NM edge cases | 2001NM-300001 .. 300013 (mobile 0173330 + 4 digits) | O'Neil & Sons <..>, Bangla name, very long name, 1 Tk, paisa (1250.05), 12,500,000 Tk, govt, surcharge, no dues x2, several months, two customers with one mobile |
| Metered MM | 2003IN-200001 .. 200030 (mobile 0174440 + 4 digits) | 1 to 4 unpaid months each, oldest first |
| MM edge cases | 2003IN-300001 .. 300004 (mobile 0175550 + 4 digits) | decimal bill, 12 months, all paid, big bill 250,000+ for Chalan / Pay Order with AIT |
| Installment MP | 2001CN-200001 .. 200020 (mobile 0175550 + 4 digits) | 1 to 6 installments, last one with surcharge on every 4th |
| MP edge cases | 2001CN-300001, 300002 (mobile 01766600001/2) | decimal, all paid |
| Demand note DN | 2001CM-200001 .. 200020 (mobile 0177770 + 4 digits) | 1 to 4 notes each, codes DN300001 ... |
| DN edge cases | 2001CM-300001, 300002 (mobile 01788800001/2) | quotes + ampersand in details (DN900001), all paid |

The first customers (2001NM-117895, 100002 ... 100011, 2003IN-100296 ..., 2001CN-100819 ..., 2001CM-100770 ...) are unchanged.
