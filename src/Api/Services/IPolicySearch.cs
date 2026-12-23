namespace Api.Services;

// What the SearchPolicy tool needs from a policy search. Two implementations exist:
// PolicySearch (keywords, no Azure) and AzureSearchPolicy (Azure AI Search, hybrid).
// This is a real boundary, not a speculative one: the app picks one at startup.
public interface IPolicySearch
{
    string Search(string query);
}
