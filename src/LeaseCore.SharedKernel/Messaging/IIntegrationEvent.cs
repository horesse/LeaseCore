namespace LeaseCore.SharedKernel.Messaging;

/// <summary>
/// A fact a module announces to the others. Integration events travel through Kafka (docs/kafka.md): every one must
/// have a topic in <c>IntegrationTopics</c>, which an architecture test checks, because Wolverine silently drops a message
/// nobody is subscribed to. Requests and commands (<c>Get…</c>, <c>Notify</c>) are not integration events.
/// </summary>
public interface IIntegrationEvent;
