# Pulonia mission system design overview

> Archived on 2026-10-24: The original overview text of `Docs/design/automation-system.md` has been replaced by [Pulonia Architecture Overview](../README.md). The following is the original text and does not represent the current implementation; only the relative link path has been corrected.

Status: Design baseline and development entry. 2026-10-02 Split by topic; the current implementation progress and acceptance conclusions are maintained at [development plan](development-plan.md).

Goal: Ordinary players can choose the characters to be cultivated and the items to be collected and host them with one click; advanced players can use the task tree to combine abilities; developers can use the same C#/JS execution entrance. The new menus and pages eventually replace the old implementations of configuration groups, one-stop services, map tracking and JS management, reusing reliable underlying capabilities.

## Where to start

Read [User Stories and Boundaries](../requirements.md) first, then [Development and Step-by-Step Acceptance Plan](development-plan.md). When only discussing a certain function, open the corresponding topic directly; the original large document content has been moved to the following files.

If you want to first understand the purpose and level of each current class, read [type responsibilities and relationship diagram](task-model.md#先看清当前类型的职责和关系). This section identifies the need for configuration, operational preparation, and types of technical assistance, and lists individually the simplification recommendations that have not yet been implemented.

| Documentation | Content |
| --- | --- |
| [User Stories and Design Boundaries](../requirements.md) | 12 stories, scope constraints, and mapping of stories to design and development steps |
| [Research basis](../research.md) | 23 GitHub issues, 10 JS scripts, ontology and d-v3 code basis |
| [Entity, task tree and configuration](task-model.md) | Current type responsibility, hierarchy, necessity and relationship diagram, complete ER, tree JSON, configuration priority, executable tree selection and closure suggestions |
| [Execution, recovery and API](../execution.md) | Serial execution, resource life cycle, cancellation, exception recovery, continuation and C#/JS interface |
| [Triggering, hosting and multiple accounts](scheduling-and-managed.md) | In-program timing/hot keys, goal planning, account switching |
| [Physical Plan Design](../proposals/resin-plan.md) | Terminology, Confirmed Requirements and Player Research, Solution Binding and Stateless Planning, ER Diagrams and Class Diagrams, UI/UX and Precomputed Display |
| [Results, CD and file storage](../results-and-storage.md) | Evidence of success, cycle quota, deduplication, JSON status and failure recovery, dependency selection |
| [Identification and disk path management](../identifiers-and-paths.md) | Short ID rules, resource storage directory layout, cancel fetch cache, path length budget |
| [Interface and new tasks](../user-interface.md) | New menu, tree table, one-stop layout, configuration editing, resource search and entire directory addition |
| [Refactoring and Migration](../migration.md) | Old code decoupling, d-v3 reuse, data import, old entry replacement boundary |
| [Development and step-by-step acceptance plan](development-plan.md) | Deliverables at each step, user acceptance focus, acceptance records and key scenarios |

## Core Decisions

1. Use `BetterGenshinImpact.Pulonia` namespace and `PuloniaTask` related entities; retain d-v3’s `root_task / children` tree format.
2. The one-stop configuration is `PuloniaTaskPlan` the same as the normal plan, and `purpose` (General/OneDragon) is used to distinguish the interface ownership; the one-stop page uses the old OneDragonFlowPage left and right layout, and is not a reskin of the task plan UI. The current physical plan is designed to bind the existing task plan, and only calculates the fields explicitly selected to follow, without adding, enabling or rearranging tasks; automatically generating task plans is a follow-up capability, see [physical plan design](../proposals/resin-plan.md) for details. All entries reuse the same storage, model and execution semantics, and the executors do not differentiate their uses.
3. The main chain maintains "entrance → task service → type executor", and file storage bypass provides support. Allows centralized construction of read-only execution trees; the specific form is combined with the user's real configuration acceptance at the model stage, and the second runtime representation is no longer prohibited, nor does the conversion/scheduling chain of layer-by-layer forwarding be copied.
4. Separate triggering, request validity and resource CD; fix the version and parse the effective configuration before starting execution, and separate the running status and editing model. Timing and hotkeys only take effect when the program is running.
5. Game sessions and screenshots are obtained on demand. Shell and pure computing tasks do not force the screenshotter to be started; the first version is executed serially and input ownership is jointly managed.
6. The completion results must be accompanied by evidence. The end of execution does not automatically equal the success of collection or reward collection; node-level continuation and limited exception recovery are supported.
7. No introduction of Quartz, SQLite, ORM or general workflow framework. Uses .NET dispatch loops, existing hotkeys, and JSON files; no new third-party libraries are currently required.

## Development Agreement

**After completing the implementation and self-examination of each step, it is submitted to the user for acceptance and stopped; the next step can only be started after receiving clear approval. ** Substeps follow the same rules. Successful compilation cannot replace user acceptance; the start of implementation is subject to the records of user instructions and development plans.

The acceptance is carried out by the user by selecting the real configuration, real resources and actual usage scenarios. `examples` JSON or pre-made success data for acceptance is not provided or maintained. Compilation, unit testing, static checking and proxy construction data passing are only development self-checks and do not prove that the real data is compatible or the business is correct; if no clear conclusion is obtained from the user, it remains pending acceptance. See [Acceptance Rules for Development Plan](development-plan.md#当前状态与验收规则) for specific standards.

The basic task system is available first, and then reliable scheduling, migration, multiple accounts and target hosting are added. Complete box, inventory and relic identification are accepted step by step according to abilities, and missing abilities are clearly marked. Specific steps and acceptance records are only maintained at [Development Plan](development-plan.md), and other documents do not save a separate set of progress.

## Basis and maintenance method

Code basis: ontology `893777b4a`, local `d-v3@b7aa7fc66`; script basis is fixed to remote submission `6be613e7dbb3debf7b242146fbee43ddd8a1b4a1`. The research used static source code and document reading, without switching branches or running the game; the issue status is the status on the day of verification, see [Research basis](../research.md) for details.

For new requirements, first update the user story and source, and then modify the corresponding topic; when it involves an accepted contract or a change in the development scope, the plan will be updated simultaneously and the relevant parts will be resubmitted for acceptance. Only Markdown is modified during the design and finishing phase; during the implementation phase, it is delivered gradually according to the development plan.
