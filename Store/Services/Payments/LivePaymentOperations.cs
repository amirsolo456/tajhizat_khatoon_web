using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

internal sealed class LivePaymentOperations(DbContextOptions<KhatoonDbContext> options,PaymentRuntime runtime)
{
    internal DormantLivePaymentCoordinator Coordinator()=>new(()=>new KhatoonDbContext(options),runtime,TimeProvider.System);
}
internal sealed class LivePaymentWorker(IServiceScopeFactory scopes,PaymentRuntime runtime,ILogger<LivePaymentWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if(!runtime.Reconciliation)return;
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var coordinator=scope.ServiceProvider.GetRequiredService<LivePaymentOperations>().Coordinator();
                await coordinator.ReconcileDueAsync(stoppingToken);
                await coordinator.SweepExpiredAsync(stoppingToken);
            }
            catch(OperationCanceledException)when(stoppingToken.IsCancellationRequested){return;}
            catch(Exception e){logger.LogWarning("Payment recovery will retry ({ErrorType}).",e.GetType().Name);}
            try{await Task.Delay(TimeSpan.FromSeconds(30),stoppingToken);}
            catch(OperationCanceledException){return;}
        }
    }
}
