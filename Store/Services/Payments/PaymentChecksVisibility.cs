using System.Runtime.CompilerServices;

// The offline test harness may substitute an in-memory transport.
[assembly: InternalsVisibleTo("Store.Payment.Checks")]
[assembly: InternalsVisibleTo("Store.PaymentAttempt.Checks")]
