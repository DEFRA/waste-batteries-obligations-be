namespace WasteBatteriesObligationsBe.Events.Consumer;

internal sealed record EventMessage(string MessageId, string ReceiptHandle, string Body, int ReceiveCount);
