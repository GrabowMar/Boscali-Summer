namespace BoscaliSummer.Features.Support.Domain.Space
{
    internal enum TaskedReceiptState : byte { Pending, Launching, Launched, Refused }

    internal static class TaskedReceipts
    {
        public static TaskedReceiptState State(TaskedOutcome outcome, bool postLaunching)
        {
            switch (outcome)
            {
                case TaskedOutcome.Queued: return postLaunching ? TaskedReceiptState.Launching : TaskedReceiptState.Pending;
                case TaskedOutcome.Fired: return TaskedReceiptState.Launched;
                default: return TaskedReceiptState.Refused;
            }
        }

        public static string Words(TaskedReceiptState state, TaskedOutcome outcome, int detail)
        {
            switch (state)
            {
                case TaskedReceiptState.Pending: return "PENDING · " + TaskedWords.Of(TaskedOutcome.Queued);
                case TaskedReceiptState.Launching: return "LAUNCHING · STAND BY";
                case TaskedReceiptState.Launched: return "SHOT · " + TaskedWords.Of(TaskedOutcome.Fired);
                default: return TaskedWords.Of(outcome, detail);
            }
        }
    }
}
