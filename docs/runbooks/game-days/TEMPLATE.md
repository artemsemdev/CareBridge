# Game day: &lt;the failure, in a few words&gt;

<!-- Copy this file to docs/runbooks/game-days/<yyyy-mm-dd>-<slug>.md. Times in UTC. No PHI, no secrets: placeholders
     for connection strings and passwords, counts and ids instead of payloads. Delete the comments when done. -->

**Date:** yyyy-mm-dd
**Runbook exercised:** &lt;a link to the runbook, for example `[Service degradation](../service-degradation.md)`&gt;
**Environment:** the local stack, commit `<sha>` (Aspire AppHost, Release build, throwaway containers), on &lt;machine&gt;
**Participants:** &lt;who injected, who responded; the responder should not know the failure in advance if possible&gt;

---

## Goal

<!-- One or two sentences: which runbook and which property is tested (detection, containment, no event loss). -->

## Setup

<!-- How the stack ran and the load it carried, exactly enough to repeat it:
     - aspire run -- --AppHost:PersistData=false --AppHost:StartDeviceSimulator=true (or the e2e/perf harness)
     - the load: the device simulator, a persona reading a screen through the BFF every second, k6, ...
     - the baseline before the failure: resources healthy, request success rate, key counts, dead letters 0 -->

## The failure

<!-- What was injected, how (the exact command), and the realistic event it stands for (in Azure terms too).
     How it is undone. -->

## Hypothesis

<!-- What the system and the runbook should do: what users see, which signal detects it and how fast, what is lost
     (expected: nothing). Write it before the injection. -->

## Timeline (UTC)

| Time | Event |
|---|---|
| hh:mm:ss | Failure injected |
| hh:mm:ss | First symptom (what, where) |
| hh:mm:ss | Detected by (signal) |
| hh:mm:ss | Runbook step n: action |
| hh:mm:ss | Mitigated |
| hh:mm:ss | Recovered (all verification checks pass) |

## Detection

<!-- Which signal fired first, which ones should have and did not; time to detect. Locally and what Azure would show. -->

## Following the runbook

<!-- Step by step, as written at the start: what each step said, what you did, what happened. -->

| Step | Runbook said | What happened |
|---|---|---|

## Recovery and verification

<!-- The runbook's verification, with the numbers: health, requests, backlog, dead letters, producer and consumer
     counts (no event loss), duplicates. -->

## What the runbook got wrong or missed

<!-- Each finding and the change made to the runbook (or the follow-up issue when it needs code). -->

| Finding | Change |
|---|---|

## Follow-ups

<!-- Issues or decisions that need code, configuration or another runbook. -->

## Clean-up

<!-- How the stack was stopped and that nothing was left running. -->
