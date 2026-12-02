using Azure.Messaging.ServiceBus;

internal static class Probe
{
    public static async Task RunAsync(ServiceBusClient client)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token = timeout.Token;
        await using var sender = client.CreateSender("orders");
        await using var shipping = client.CreateReceiver("orders", "shipping");
        await using var processor = client.CreateSessionProcessor("orders", "billing", new ServiceBusSessionProcessorOptions
        {
            AutoCompleteMessages = false,
            MaxConcurrentCallsPerSession = 1,
            SessionIds = { "order-1" },
        });

        var billingDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string[] expected = ["ordinary-1", "ordinary-2", "billing-replay", "explicit-dead-letter", "exhaust-delivery"];
        var received = new List<string>();
        processor.ProcessMessageAsync += async args =>
        {
            var message = args.Message;
            if (message.MessageId == "exhaust-delivery")
            {
                if (!received.Contains(message.MessageId))
                    received.Add(message.MessageId);
                Console.WriteLine($"Billing delivery attempt {message.DeliveryCount}");
                await args.AbandonMessageAsync(message, cancellationToken: args.CancellationToken);
                return;
            }

            received.Add(message.MessageId);
            if (message.MessageId == "explicit-dead-letter")
                await args.DeadLetterMessageAsync(message, "spike-rejection", cancellationToken: args.CancellationToken);
            else
                await args.CompleteMessageAsync(message, args.CancellationToken);

            if (received.Count > expected.Length)
                billingDone.TrySetException(new InvalidOperationException("Unexpected billing delivery."));
        };
        processor.ProcessErrorAsync += args =>
        {
            billingDone.TrySetException(args.Exception);
            return Task.CompletedTask;
        };

        await processor.StartProcessingAsync(token);
        foreach (var message in new[]
        {
            CreateMessage("ordinary-1"),
            CreateMessage("ordinary-1"),
            CreateMessage("ordinary-2"),
            CreateMessage("billing-replay", replayTo: "billing"),
            CreateMessage("wrong-subject", subject: "OrderCancelledV1"),
            CreateMessage("wrong-target", replayTo: "inventory"),
            CreateMessage("explicit-dead-letter", replayTo: "billing"),
            CreateMessage("exhaust-delivery", replayTo: "billing"),
        })
        {
            await sender.SendMessageAsync(message, token);
        }

        foreach (var id in expected.Take(2))
        {
            var message = await shipping.ReceiveMessageAsync(TimeSpan.FromSeconds(10), token);
            Require(message?.MessageId == id, $"Expected shipping delivery {id}, got {message?.MessageId}.");
            await shipping.CompleteMessageAsync(message!, token);
        }
        Require(await shipping.ReceiveMessageAsync(TimeSpan.FromSeconds(3), token) is null,
            "Shipping received a replay, a nonmatching subject, or a duplicate.");

        await using var deadLetters = client.CreateReceiver("orders", "billing", new ServiceBusReceiverOptions
        {
            SubQueue = SubQueue.DeadLetter,
        });
        var reasons = new Dictionary<string, string>();
        for (var index = 0; index < 2; index++)
        {
            var message = await deadLetters.ReceiveMessageAsync(TimeSpan.FromSeconds(10), token)
                ?? throw new InvalidOperationException("Expected two dead letters.");
            reasons.Add(message.MessageId, message.DeadLetterReason);
            await deadLetters.CompleteMessageAsync(message, token);
        }

        await processor.StopProcessingAsync(token);
        if (billingDone.Task.IsFaulted)
            await billingDone.Task;
        Require(received.SequenceEqual(expected), $"Unexpected billing deliveries: {string.Join(", ", received)}");
        Require(reasons.GetValueOrDefault("explicit-dead-letter") == "spike-rejection", "Incorrect explicit reason.");
        Require(reasons.GetValueOrDefault("exhaust-delivery") == "MaxDeliveryCountExceeded", "Incorrect retry-exhaustion reason.");
        Console.WriteLine($"Billing in session order: {string.Join(", ", received)}");
        Console.WriteLine("Shipping: ordinary-1, ordinary-2");
        Console.WriteLine($"Dead letters: {string.Join(", ", reasons.Select(pair => $"{pair.Key}={pair.Value}"))}");
    }

    private static ServiceBusMessage CreateMessage(string id, string subject = "OrderPlacedV1", string? replayTo = null)
    {
        var message = new ServiceBusMessage(id) { MessageId = id, Subject = subject, SessionId = "order-1" };
        if (replayTo is not null)
            message.ApplicationProperties["ReplayTo"] = replayTo;
        return message;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
