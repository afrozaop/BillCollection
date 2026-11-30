using BillCollection.Models.KGDCL;
using Microsoft.EntityFrameworkCore;

namespace BillCollection.Models;

// KGDCL (Karnaphuli Gas) tables. Mapped by the data annotations of the entity classes,
// so the scaffolded ApplicationDbContext.cs does not have to be touched.
public partial class ApplicationDbContext
{
    public virtual DbSet<KGDCLTransaction> KGDCLTransactions { get; set; }

    public virtual DbSet<KGDCLPendingPayment> KGDCLPendingPayments { get; set; }

    public virtual DbSet<KGDCLTxnLog> KGDCLTxnLogs { get; set; }
}
