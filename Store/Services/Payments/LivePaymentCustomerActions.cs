using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

public sealed class LivePaymentCustomerActions(DbContextOptions<KhatoonDbContext> options,PaymentRuntime runtime)
{
    public bool CanCancel=>runtime.Reconciliation;
    public Task<bool> CancelAsync(long owner,string number,CancellationToken ct)
        =>runtime.Reconciliation?new DormantLivePaymentCoordinator(()=>new KhatoonDbContext(options),runtime,TimeProvider.System).CancelOwnedAsync(owner,number,ct):Task.FromResult(false);
}
