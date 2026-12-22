namespace Api.Agents;

// Anything that can answer a customer message. The mock agent implements it today;
// the Foundry agent will implement it later. Program.cs only depends on this interface.
public interface IChatAgent
{
    Task<string> ReplyAsync(string sessionId, string message);
}
