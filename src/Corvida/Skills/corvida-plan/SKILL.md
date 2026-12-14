---
name: corvida-plan
description: Break down a task or feature request into a Corvida Kanban plan, creating tasks via the Corvida MCP tools and assigning each task to the board member best suited for it, and handing approval-needed items (questions for the user, sudo/elevated installs, destructive operations, actions touching external/shared systems) to the built-in Human member. Use when the user asks to plan work with Corvida, wants a project tracked as Corvida tasks, or invokes /corvida-plan.
---

# Corvida Plan

Turns a task/feature request into tracked Corvida Kanban tasks, handing anything that requires human action to the built-in Human member so implementation can later proceed autonomously on everything else. AI agents on the board (run by Racka from the Corvida desktop app) pick up the To Do tasks assigned to them on their own.

## Quick start

1. Ask the user which Corvida board to use (existing board name, or a new one to create).
2. Ensure the board has the `To Do`, `In Progress` and `Done` groups, creating any missing ones.
3. Break the request into discrete, actionable tasks.
4. For each task, decide who does it: the board member best suited, or the Human (agent ID `human`) when a person has to act (see criteria below).
5. Create all tasks in `To Do` via `create_task`, assign them with `assign_agent`, then record their order with `add_dependency`.
6. Check the result with `get_pert_schedule` and report the plan back to the user.

## Workflow

- **Resolve the board**: call `list_boards`. If the user's board exists, use it; otherwise `create_board`.
- **Ensure groups**: call `get_board`; `add_group` for any of `To Do` / `In Progress` / `Done` that's missing. A board's own `To-Do` / `In-Progress` columns count as the same (new boards are created with those names). Never rename or remove existing groups you didn't just create.
- **Know the members**: `get_board` lists the member IDs, `list_agents` their names, descriptions and whether they are AI agents (`isAiAgent`). The Human (`human`) belongs to every board.
- **Decompose the work**: split the request into tasks small enough to implement and verify independently. Give each a clear title, a description with enough context to execute later without re-deriving it (why + what "done" looks like), and a priority.
- **Assign to the Human** (`assign_agent(boardId, taskId, "human")`) instead of an agent when a task involves any of:
  - a question that only the user can answer (missing requirement, ambiguous choice)
  - installing or configuring something that needs sudo or elevated/system-level permissions
  - a destructive or hard-to-reverse operation (force-push, `reset --hard`, dropping data, deleting branches/files)
  - an action visible to or affecting shared/external systems (opening a PR, sending a message, publishing, calling a paid/external API)

  Write these task descriptions as a direct, answerable ask: what decision or action is needed, and why it's blocking.
- **Assign the rest**: give each task to the member whose description fits it best (`assign_agent`). An AI agent starts on its tasks by itself as soon as they are assigned and not waiting for a prerequisite, so assign to AI agents only what is ready to be worked on. Leave a task unassigned only if no member fits.
- **Create tasks**: `create_task` into the `To Do` group. Keep titles and descriptions in English regardless of the conversation language. Pass a three-point estimate in days (`estimateOptimistic` / `estimateMostLikely` / `estimatePessimistic`) when you can judge the size of the work.
- **Record the order**: for every task that can only start once another one is finished, call `add_dependency(boardId, taskId, dependsOnTaskId)`. Add only real prerequisites, not a chain through everything — tasks without a dependency between them are what can be done in parallel. A Human task can be a prerequisite too (e.g. an answer the implementation needs).
- **Check the schedule**: `get_pert_schedule` returns the phases (tasks of one phase can run in parallel), the critical path and the expected duration. If it reports a dependency cycle, remove the dependency that is wrong.
- **Report back**: list what was planned (count per assignee), the phases and the critical path, and what needs the user's attention (the Human's tasks, each with a one-line reason).

## Notes

- This skill only plans — it does not execute tasks. AI agents running on the Racka page work on their own tasks; use the `corvida-implement` skill (or `/corvida-implement`) to work through the rest.
- If the board/groups already exist from a prior planning pass, add to them rather than duplicating — check existing task titles via `list_tasks` before creating near-duplicates.
