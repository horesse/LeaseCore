namespace LeaseCore.Api.IntegrationTests;

/// <summary>Waits for what the outbox delivers after the request returns.</summary>
internal static class Eventually
{
    public static async Task<T> Async<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }
    }
}
