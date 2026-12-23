using BillCollection.Models.BGDCL;
using Microsoft.EntityFrameworkCore;

namespace BillCollection.Models;

// BGDCL (Bakhrabad Gas) tables. Mapped by the data annotations of the entity classes,
// so the scaffolded ApplicationDbContext.cs does not have to be touched.
public partial class ApplicationDbContext
{
    public virtual DbSet<BGDCLTransaction> BGDCLTransactions { get; set; }

    public virtual DbSet<BGDCLPendingPayment> BGDCLPendingPayments { get; set; }

    public virtual DbSet<BGDCLTxnLog> BGDCLTxnLogs { get; set; }
}
