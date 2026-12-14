---
name: corvida-implement
description: Work through a Corvida Kanban board's To Do tasks via the Corvida MCP tools, moving each through To Do -> In Progress -> Done, while handing anything needing sudo/elevated access, destructive operations, actions on external/shared systems, or user input to the built-in Human member instead of performing it directly. Use when the user asks to implement, execute, or work through Corvida tasks, or invokes /corvida-implement.
---

# Corvida Implement

Executes tasks tracked on a Corvida board, keeping humans in the loop for anything that shouldn't be done unattended.

## Quick start

1. Identify the board (ask the user, or resume the one just planned).
2. `list_tasks` / `get_board` for the `To Do` group.
3. For each task: if it turns out to need human action, `handoff_task` it to `human` and explain why; otherwise `move_task` to `In Progress`, do the work, then `complete_task` with the outcome.
4. Keep going through the remaining independent tasks even if some go to the Human.
5. Finish with a summary: done, handed to the Human (with what's needed), failed.

## Workflow

- **Resolve the board**: the same board used for planning; confirm with the user if ambiguous.
- **Columns**: the To Do column may be named `To Do` or `To-Do`, In Progress `In Progress` or `In-Progress`. Get the group IDs from `get_board`.
- **Pull work**: get tasks currently in `To Do` that are unassigned or assigned to you. Leave tasks assigned to an AI agent (`list_agents` shows `isAiAgent`) alone: Racka runs that agent and it picks them up itself. Call `get_pert_schedule` and take them phase by phase, critical tasks first within a phase, unless the user specifies an order. Only start a task whose `dependsOn` tasks are all in `Done`; a task still waiting for a prerequisite stays in `To Do` until that prerequisite is finished.
- **Before starting each task**, re-check whether it actually requires human action (criteria below). If so, `handoff_task(boardId, taskId, "human", note)` with the specific question or action needed as the note, and move on — don't block the rest of the queue on it.
- **Human-routing criteria** (same as the planning skill): a question only the user can answer; sudo/elevated-permission installs or system changes; destructive/hard-to-reverse operations (force-push, `reset --hard`, deleting data/branches/files); actions touching external or shared systems (PRs, messages, publishing, external APIs).
- **Execute normal tasks**: `move_task` to `In Progress` before starting (so board state reflects reality mid-run), do the implementation work with the project's normal tools, then `complete_task` with a short summary of what was done and any follow-ups (it moves the task to `Done`).
- **On failure**: don't complete it. `update_task` with what went wrong and leave it in `In Progress`, or `handoff_task` it to `human` if resolving the failure requires a human decision.
- **Never resolve the Human's tasks yourself** — they exist because the action isn't safe or appropriate to take autonomously. Only take a task back from the Human once the user has explicitly answered or approved it in the conversation.
- **Finish with a summary**: counts of Done / still In Progress / handed to the Human, and for each Human task a one-line reason so the user knows exactly what's blocking.

## Notes

- Use the `corvida-plan` skill (or `/corvida-plan`) first if the board doesn't have tasks yet.
- If a `To Do` task is too vague to execute safely, treat it as a question and hand it to `human` rather than guessing.
- The Human is a built-in board member (agent ID `human`) with its own lane on every board, not a column. Older boards may still have a `Human` column from before; leave it as it is.
