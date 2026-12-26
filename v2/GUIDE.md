# How to work on this with your agents

This one is for you, not for the agents. Your agents get their rules from `AGENTS.md` in the root. Most tools read that file by themselves. If yours doesn't, start every chat with "Read AGENTS.md and follow it".

## Who does what

| You | Your agents |
|---|---|
| Pick the next task | Find the cause, write the code and the tests |
| Play the game test with a second player | Build, run the checks, write the test steps for you |
| Decide when something goes public | Never publish by themselves |

An agent can't see the game. When it says something works, it has only read the code. **It works when you and a second player saw it.**

## What you need

- Bannerlord 1.5.7
- Diplomacy 1.5.7, with Harmony, ButterLib, UIExtenderEx and MCM
- A Coop nightly for the server and for every player, because Coop 0.1.9 doesn't have the API
- A PC that can run the dedicated server and the game, and a friend for the second player
- For the build, the .NET 8 SDK or newer and PowerShell 7

If your agents run on Linux, they can run the unit tests there, and build with `-p:GameBin=<folder with the TaleWorlds DLLs>` and `-p:CoopBin=<Coop's bin folder>`. I only ever built it on Windows, so expect a small fix or two. The game test always needs a Windows PC.

## The loop for every change

1. Give one task to one chat. Small tasks go well, big ones go wrong.
2. Let it write the change and a test, and ask to see the output of the checks.
3. Open a new chat and let it review the change. A fresh one finds more than the one that wrote it.
4. Play the test steps with two players, on the exact file you built. Any change after that means playing it again.
5. Keep the server's log and both players' logs, also when everything looked fine. Let an agent search them for `Failed to` and `Exception`.
6. Merge when it was played and the logs are clean.

Try things on a copy of your save.

## Prompts you can paste

**Your first day**

> Read AGENTS.md and v2/HANDOVER.md in full. Then tell me in plain words what this mod does, what is left to do, and what you need from me. Don't change anything yet.

**First build**

> Build v2 and run every check from section 5 of the handover that works on this machine. Show me the last lines of each. List what you couldn't run and why. Then write me the steps to start a dedicated server with it, and tell me which log line proves that Diplomacy started.

**First server start**

> Here is the server's log. Tell me if Diplomacy started and if the addon loaded, and quote the lines. If there is a FATAL line, find the cause in the code before you change anything.

**Next task**

> Take the next open point from section 6 of the handover. Tell me your plan in five lines first. Then do it by the steps in AGENTS.md and end with the game test I have to play.

**A bug**

> This happened. I did (your clicks), player 1 saw (what), player 2 saw (what), I expected (what). The logs of the server and both players are attached. Find the cause and quote the log line and the code line. Fix it only after you wrote a test that fails because of it.

**Review in a new chat**

> Review the change on this branch against AGENTS.md. Look for things that only change one PC, checks the server doesn't make, patches that also run in single player, and claims nobody tested. Give me a list with file and line. Don't change anything.

**After an update of Diplomacy, Coop or the game**

> Diplomacy (or Coop, or the game) updated to version X. Run both PowerShell checks from section 5 against the new files. Tell me what moved, before you change any code.

## When to stop an agent

- It wants to rewrite a file that worked, for a small change
- It fixes the same bug for the third time. Start a new chat with the logs and let it find the cause again
- It switches off a test or a warning to get a green build
- It says it works and can't show you the output

## When you ask me

Mention me with @Coodsz on the PR. Best is to add what you changed, what you played and with how many players, and the logs. When the Coop API is missing something you need, tell me too, so we can ask the Coop team for it.
