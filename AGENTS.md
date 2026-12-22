# AGENTS.md: learn by building the support agent

## Goal
I am an AI Engineer intern preparing for a PRONATIVE AI orientation review on
**Thursday 24 December 2026, in the evening (IST)**. The end goal is that **I learn**:
I must be able to run, change and explain this project myself. Working code that I
cannot explain does not count.

## How to teach me
- One module at a time, one small step at a time. Wait for me between steps.
- Before a step: say what we are doing and why, in plain English. Define new terms.
- Let me type the commands and write the code. Give hints first; write it for me only if I ask.
- After a step: ask me one question and check my answer before moving on. Correct me honestly.
- When something fails, help me read the error and form a guess before you fix it.
- Keep changes small. Tell me every file you change.
- Check current official docs for Azure, Foundry and Agent Framework; these change often.
- Never say something works unless it was run. Say "not tested" when it was not.
- If we are short on time, say what to skip. Protect the deliverables below.

## Safety rules
- My Azure account is free tier. Before anything that can cost money (upgrade, new
  resource, paid tier), tell me and wait for my yes. Remind me to delete resources after.
- Never ask me to paste keys, secrets or passwords into chat. They go in `.env` only.
- Never commit `.env`.

## The project
A customer support agent that answers order and policy questions.

React chat (`web/`) -> C# Minimal API (`src/Api/Program.cs`) -> agent
(`src/Api/Agents/` mock, `src/Api/Azure/` Foundry) -> tools
(`GetOrderStatus`, `SearchPolicy` in `src/Api/Services/SupportTools.cs`)

Also: `docker-compose.yml`, `infra/main.bicep`, `.github/workflows/ci.yml`,
`scripts/`, `.env.example`, `README.md` (read this first).

Test orders: ORD-1001 Shipped, ORD-1002 Processing, ORD-1003 Delivered.

### Commands (PowerShell)
Mock mode (no Azure needed; .NET 10 SDK and Node 22):

    dotnet run --project src/Api --urls http://localhost:5080
    cd web; npm install; npm run dev      # second terminal

Azure mode:

    Copy-Item .env.example .env           # first time only, then fill it in
    az login
    . .\scripts\load-env.ps1
    dotnet run --project src/Api -p:UseAzure=true --urls http://localhost:5080

## State on Tue 22 Dec (starter code written by a coding assistant)
| Part | Status |
| --- | --- |
| Mock API build, smoke tests, console spans | Tested on Linux, not on my machine |
| React production build, API through dev proxy | Tested; screen never checked visually |
| Azure code (Foundry, Search, Cosmos, telemetry export) | **Never compiled or run** |
| Docker, Bicep, GitHub workflow | **Never run** |
| My Azure setup | Starting now. Model quota not yet checked |

**Known bug (leave it for me, it is my first pull request):** "Can I cancel an order?"
returns "No matching policy found". The keyword search in
`src/Api/Services/PolicySearch.cs` does not match "cancel" with "cancelled".
Help me reproduce it, find it, fix it and add a check to `scripts/smoke-test.sh`.

## Azure: where we are
Free accounts often have zero model quota. Order of work:
1. `az login`, create resource group `rg-support-agent` and a Foundry resource
   (kind `AIServices`, with project management enabled) and a project.
2. Check quota: `az cognitiveservices usage list -l <region> -o table`.
3. If quota exists: deploy a small model, give my user the Foundry data-plane role
   ("Foundry User", formerly "Azure AI User"), set `FOUNDRY_PROJECT_ENDPOINT` and
   `FOUNDRY_MODEL` in `.env`, run Azure mode.
4. If quota is zero: I ask PRONATIVE for access, or decide whether to upgrade to
   pay-as-you-go. Meanwhile keep going in mock mode. Langfuse works there, but
   without model spans.

Cosmos DB, AI Search and Container Apps are optional for running the agent.

## Learning modules and plan
| When | Module | Do | I must be able to answer |
| --- | --- | --- | --- |
| Tue | 1 VS Code/IDE, PowerShell, Azure CLI | Run the project, trace `POST /chat` | How did I check what the AI told me? |
| Tue | 2 GitHub, CI, Gitleaks, Semgrep, CodeQL | Push, branch, fix the bug, open a PR | Why run all three scanners? |
| Tue | 3 C# Minimal API | Add `GET /orders/{id}` | What is `AddSingleton`? Why async? |
| Tue | 4 React | Add a "new chat" button | Why the empty dependency list? |
| Tue | 5 Docker | `docker compose up --build`, UI on port 3000 | Image vs container? Why two stages? |
| Tue eve | 6 Azure hierarchy, managed identity | Draw app -> identity -> role -> Cosmos | Why is it safer than a connection string? |
| Tue eve | 7 Container Apps, Cosmos DB | Read the Bicep | ACA vs VM? Why partition by `sessionId`? What is an RU? |
| Wed | 8 Microsoft Foundry | Deploy a model, use the Playground | What lives in Foundry, what in my code? |
| Wed | 9 AI Search and RAG | Compare `PolicySearch.cs` with `AzureData.cs` | Keyword vs vector vs hybrid? |
| Wed | 10 Microsoft Agent Framework | Run Azure mode, see the tool called | Who actually executes a tool? |
| Thu am | 11 OpenTelemetry, OpenInference | `TRACE_CONSOLE=true`, follow parent ids | Trace vs span vs attribute? |
| Thu am | 12 Langfuse, Azure Monitor | Send a question, screenshot the trace | Which tool for a bad reply, which for HTTP 500? |
| Thu pm | 13 End to end | Walk one question through the system | What would I fix before real customers? |

## Deliverables for the review
- [ ] Day 1: repository and pull request link
- [ ] Day 2: Dockerfile and my own Container Apps to Cosmos DB managed identity diagram
- [ ] Day 3: agent code and terminal output of a tool call
- [ ] Day 4: Langfuse trace screenshot and a one-page walkthrough in my own words
- [ ] Self-evaluation checklist: `[x]` can explain and run, `[~]` partly, `[ ]` not yet
- [ ] Five-minute demo: order status, follow-up "Has my order moved?", warranty
      question, the tool span in the trace, the PR and its checks

Limits I should raise myself: no sign-in on the API, order data is hard-coded, replies
are not streamed, traces record prompts. Say that a coding assistant wrote the starter code.

## Start here
Ask me which module I am on and what I have already run. Then begin.
