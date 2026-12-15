export type Score = 1 | 2 | 3 | 4 | 5
export type ItemKind = 'question' | 'coding' | 'design' | 'decision'

export interface InterviewItem {
  id: string
  sectionId: string
  kind: ItemKind
  title: string
  prompt: string
  followUps: string[]
  strongSignals: string[]
  warningSigns: string[]
  weight: number
  code?: string
  optional?: boolean
}

export interface InterviewSection {
  id: string
  code: string
  title: string
  minutes: number
  items: InterviewItem[]
}

export const scoreLabels: Record<Score, string> = {
  1: 'No evidence',
  2: 'Below senior',
  3: 'Meets bar',
  4: 'Strong',
  5: 'Expert',
}

export const interviewSections: InterviewSection[] = [
  {
    id: 'profile',
    code: 'A',
    title: 'Profile calibration',
    minutes: 3,
    items: [
      {
        id: 'profile-ownership',
        sectionId: 'profile',
        kind: 'question',
        title: 'Verify ownership, not vocabulary',
        prompt:
          'Choose one recent enterprise project. In five minutes, explain the business outcome, architecture, your personal decisions, team size, production scale, and what went wrong.',
        followUps: [
          'Which decision was yours, and which came from an architect or platform team?',
          'What measurable production result changed because of your work?',
          'What would your teammates say you should have done differently?',
        ],
        strongSignals: [
          'Uses concrete scale, latency, throughput, cost, incident, or delivery measures.',
          'Separates personal contribution from team output without minimizing either.',
          'Explains a difficult trade-off and a lesson from an imperfect outcome.',
        ],
        warningSigns: [
          'Lists services and patterns without a coherent request-to-production story.',
          'Cannot identify a decision they personally made or defend.',
          'Claims ownership of every layer while giving no operational detail.',
        ],
        weight: 1,
      },
    ],
  },
  {
    id: 'fundamentals',
    code: 'B',
    title: 'C# and design fundamentals',
    minutes: 7,
    items: [
      {
        id: 'fundamentals-types',
        sectionId: 'fundamentals',
        kind: 'question',
        title: 'Type system, equality, and immutability',
        prompt:
          'Compare class, record, struct, record struct, interface, and abstract class. Choose appropriate representations for a Money value, a mutable claim aggregate, and a service contract.',
        followUps: [
          'Explain reference equality, value equality, boxing, and the Equals/GetHashCode contract.',
          'When does immutability improve correctness, and when can copying become expensive?',
          'How do nullable reference types change API design without changing runtime null behavior?',
        ],
        strongSignals: [
          'Selects types from identity, lifetime, mutation, allocation, and inheritance requirements.',
          'Understands record equality, struct copying, boxing through object or interfaces, and stable hash codes.',
          'Treats nullable annotations as compile-time contracts and still validates untrusted runtime input.',
        ],
        warningSigns: [
          'Says structs always live on the stack or classes always live on the heap.',
          'Uses records for every DTO or entity without considering identity and mutation.',
          'Overrides Equals without a consistent GetHashCode implementation.',
        ],
        weight: 1.1,
      },
      {
        id: 'fundamentals-runtime',
        sectionId: 'fundamentals',
        kind: 'question',
        title: 'CLR, memory, and resource ownership',
        prompt:
          'Explain what the CLR and garbage collector manage, what they do not manage, and how you would diagnose rising memory in a long-running .NET service.',
        followUps: [
          'Compare finalizers, IDisposable, IAsyncDisposable, using, and await using.',
          'What commonly causes managed memory retention even when there is no native leak?',
          'When can large object heap allocation, pooling, or static caches become harmful?',
        ],
        strongSignals: [
          'Distinguishes managed memory from deterministic release of files, sockets, streams, and native handles.',
          'Explains GC roots, event subscriptions, static references, caches, closures, and retained object graphs.',
          'Measures allocations, heap snapshots, counters, and traces before introducing pooling.',
        ],
        warningSigns: [
          'Calls GC.Collect as a routine production fix.',
          'Assumes using frees managed memory immediately.',
          'Introduces object pooling without measuring allocation pressure or ownership risks.',
        ],
        weight: 1.1,
      },
      {
        id: 'fundamentals-async',
        sectionId: 'fundamentals',
        kind: 'question',
        title: 'Async, concurrency, and collections',
        prompt:
          'Explain how async/await works in .NET and how you would safely process many independent I/O operations with bounded concurrency.',
        followUps: [
          'What problems arise from .Result, .Wait(), async void, and fire-and-forget tasks?',
          'When do Task.WhenAll, Parallel.ForEachAsync, Channels, SemaphoreSlim, or a queue fit?',
          'Which collection types are thread-safe, and does a concurrent collection make a compound workflow atomic?',
        ],
        strongSignals: [
          'Explains tasks and continuations without claiming that async creates a new thread.',
          'Propagates cancellation and exceptions and bounds concurrency based on the constrained dependency.',
          'Separates thread-safe operations from higher-level invariants that still need coordination.',
        ],
        warningSigns: [
          'Uses Task.Run around database or HTTP calls as the default scalability technique.',
          'Starts tasks without observing completion or failure.',
          'Assumes ConcurrentDictionary makes multi-step business operations transactional.',
        ],
        weight: 1.2,
      },
      {
        id: 'fundamentals-oop-solid',
        sectionId: 'fundamentals',
        kind: 'question',
        title: 'OOP and SOLID without dogma',
        prompt:
          'Use a real feature to explain encapsulation, abstraction, polymorphism, and composition. Then show where each SOLID principle changes a design decision.',
        followUps: [
          'Give an example where inheritance creates the wrong substitutability contract.',
          'How can interface segregation and dependency inversion improve tests while making a design worse if overused?',
          'What code smell suggests a class has more than one reason to change?',
        ],
        strongSignals: [
          'Protects invariants inside domain objects instead of exposing setters for every field.',
          'Explains Liskov substitution behaviorally, not merely as matching method signatures.',
          'Uses small role-based contracts and composition where variability actually exists.',
          'Recognizes that SOLID guides trade-offs rather than requiring an interface per class.',
        ],
        warningSigns: [
          'Recites acronyms but cannot connect them to change, testing, or runtime behavior.',
          'Equates OOP with inheritance or encapsulation with private fields alone.',
          'Creates speculative abstractions and factories for code with no variation.',
        ],
        weight: 1.3,
      },
    ],
  },
  {
    id: 'backend',
    code: 'C',
    title: '.NET and distributed systems',
    minutes: 8,
    items: [
      {
        id: 'backend-api',
        sectionId: 'backend',
        kind: 'question',
        title: 'Production-grade ASP.NET Core API',
        prompt:
          'Design a high-throughput ASP.NET Core endpoint that accepts an insurance claim command. Walk from HTTP boundary to persistence and response.',
        followUps: [
          'Where do validation, authorization, idempotency, cancellation, and exception mapping belong?',
          'How do async/await, connection pooling, and scoped dependencies affect throughput?',
          'What telemetry would let you diagnose a slow request in production?',
        ],
        strongSignals: [
          'Uses explicit contracts, boundary validation, policy-based authorization, cancellation tokens, and consistent problem details.',
          'Understands async I/O, thread-pool starvation, DI lifetimes, database round trips, and bounded resource usage.',
          'Connects logs, metrics, and traces with correlation or trace identifiers.',
        ],
        warningSigns: [
          'Treats async as automatically creating threads or improving CPU-bound work.',
          'Uses broad exception catches or leaks internal exceptions to clients.',
          'Places business rules exclusively in controllers or stored procedures.',
        ],
        weight: 1.3,
      },
      {
        id: 'backend-events',
        sectionId: 'backend',
        kind: 'question',
        title: 'Events, outbox, and delivery guarantees',
        prompt:
          'An API commits a claim but occasionally fails to publish ClaimCreated. Explain how you would make the state change and event publication reliable.',
        followUps: [
          'Describe the outbox transaction, publisher, retries, and cleanup lifecycle.',
          'How must consumers handle duplicate delivery and out-of-order events?',
          'When would you avoid event-driven architecture entirely?',
        ],
        strongSignals: [
          'Commits domain state and outbox record in one local transaction.',
          'Assumes at-least-once delivery and designs idempotent consumers with stable message identifiers.',
          'Discusses ordering scope, poison messages, replay, observability, and operational ownership.',
        ],
        warningSigns: [
          'Promises exactly-once behavior across a database and broker without qualifications.',
          'Uses distributed transactions as the default answer.',
          'Introduces Kafka or sagas without a business or scale reason.',
        ],
        weight: 1.5,
      },
      {
        id: 'backend-saga-data',
        sectionId: 'backend',
        kind: 'question',
        title: 'Saga boundaries and data choices',
        prompt:
          'A claim workflow reserves funds, checks fraud, stores documents, and notifies a customer. Model failure and compensation across those steps.',
        followUps: [
          'Would you choose orchestration or choreography, and why?',
          'Which data belongs in SQL Server, Cosmos DB, Redis, or object storage?',
          'How do you prevent a compensation action from making the situation worse?',
        ],
        strongSignals: [
          'Defines states, timeouts, retries, compensation limits, and manual recovery paths.',
          'Chooses persistence by access pattern, consistency, retention, and cost rather than fashion.',
          'Recognizes that compensation is a new business action, not database rollback.',
        ],
        warningSigns: [
          'Cannot identify irreversibility or human intervention points.',
          'Uses one database per service as a rule without discussing transaction boundaries.',
          'Confuses CQRS with mandatory separate physical databases.',
        ],
        weight: 1.3,
      },
    ],
  },
  {
    id: 'frontend',
    code: 'D',
    title: 'React and Angular depth',
    minutes: 7,
    items: [
      {
        id: 'frontend-react',
        sectionId: 'frontend',
        kind: 'question',
        title: 'React rendering and state design',
        prompt:
          'A large React claims screen becomes sluggish while typing and refetches data unexpectedly. Diagnose it before proposing fixes.',
        followUps: [
          'How do you distinguish render cost, network waterfalls, and expensive effects?',
          'Which state belongs locally, in context, in a server cache, or in the URL?',
          'When do memo, useMemo, useCallback, transitions, or deferred values help—and when do they add noise?',
        ],
        strongSignals: [
          'Measures with React Profiler and browser tooling before optimizing.',
          'Derives state during render, keeps effects for synchronization, and avoids unstable dependency loops.',
          'Separates server state from client UI state and explains cancellation or stale-response handling.',
        ],
        warningSigns: [
          'Adds memoization everywhere without evidence.',
          'Uses effects to mirror props into state or to perform interaction logic.',
          'Cannot explain keys, controlled inputs, stale closures, or render triggers.',
        ],
        weight: 1.4,
      },
      {
        id: 'frontend-angular',
        sectionId: 'frontend',
        kind: 'question',
        title: 'Angular reactivity and architecture',
        prompt:
          'Design the same claims screen in modern Angular. Explain component boundaries, data flow, forms, and change detection.',
        followUps: [
          'Compare signals and RxJS observables; where does each fit?',
          'How do OnPush, trackBy, async pipe, and subscription cleanup affect behavior?',
          'How would you implement route-level authorization without treating the client as the security boundary?',
        ],
        strongSignals: [
          'Uses typed reactive forms, container/presentational boundaries where useful, and explicit service responsibilities.',
          'Explains signals for synchronous state and RxJS for asynchronous streams without dogma.',
          'Understands lazy routes, interceptors, error handling, and server-enforced authorization.',
        ],
        warningSigns: [
          'Manually subscribes throughout components with no lifecycle strategy.',
          'Believes route guards secure backend resources.',
          'Cannot explain Angular change detection or observable completion.',
        ],
        weight: 1.3,
      },
      {
        id: 'frontend-quality',
        sectionId: 'frontend',
        kind: 'question',
        title: 'Frontend quality under real constraints',
        prompt:
          'How would you make an enterprise SPA accessible, testable, observable, and safe to release while several teams change it?',
        followUps: [
          'Describe your testing pyramid and what you deliberately do not test.',
          'How do you prevent design-system drift and oversized bundles?',
          'What client telemetry is useful without leaking customer data?',
        ],
        strongSignals: [
          'Covers semantic HTML, keyboard flow, focus management, validation, and automated plus manual accessibility checks.',
          'Balances unit, component, contract, and targeted end-to-end tests.',
          'Discusses code splitting, performance budgets, source-map control, redaction, and release flags.',
        ],
        warningSigns: [
          'Equates accessibility with adding ARIA labels.',
          'Relies only on snapshots or only on end-to-end tests.',
          'Logs tokens, payloads, or sensitive customer data from the browser.',
        ],
        weight: 1.2,
      },
    ],
  },
  {
    id: 'cloud',
    code: 'E',
    title: 'Azure, GCP, and delivery',
    minutes: 6,
    items: [
      {
        id: 'cloud-platform',
        sectionId: 'cloud',
        kind: 'question',
        title: 'Choose a cloud runtime deliberately',
        prompt:
          'Deploy a containerized .NET API with bursty demand. Compare Azure App Service or Container Apps with GCP Cloud Run, then choose one for a regulated enterprise.',
        followUps: [
          'Compare scaling, cold starts, networking, identity, deployment, and cost controls.',
          'Where would Azure Functions or GCP Cloud Functions be a better fit?',
          'How would the design change for private-only ingress and dependent legacy systems?',
        ],
        strongSignals: [
          'Makes a contextual choice rather than declaring one platform universally better.',
          'Covers managed identity or workload identity, secrets, private networking, autoscaling limits, and concurrency.',
          'Distinguishes request-driven services from event functions and long-running workloads.',
        ],
        warningSigns: [
          'Provides only a list of cloud products.',
          'Ignores egress, regional availability, quotas, or private connectivity.',
          'Uses long-lived cloud credentials in application configuration.',
        ],
        weight: 1.2,
      },
      {
        id: 'cloud-data-messaging',
        sectionId: 'cloud',
        kind: 'question',
        title: 'Messaging, analytics, and AI boundaries',
        prompt:
          'Compare Azure Service Bus/Event Grid and GCP Pub/Sub for claim events. Explain where BigQuery, Azure data services, and Vertex/Azure AI belong without coupling the transaction path to analytics or an LLM.',
        followUps: [
          'How do dead-lettering, ordering, replay, and schema evolution differ from a simple queue?',
          'How do you keep prompts, documents, and model output within security and retention policy?',
          'What would you measure to prove an AI summary is safe enough for staff use?',
        ],
        strongSignals: [
          'Separates transactional, integration, analytics, and AI workloads.',
          'Treats schemas, replay, idempotency, data classification, and regional controls as first-class.',
          'Uses grounded evaluation, human review, auditability, latency, and cost measures for AI.',
        ],
        warningSigns: [
          'Puts an LLM synchronously in a critical command path with no fallback.',
          'Assumes a vector database or LangChain is required for every AI feature.',
          'Cannot discuss message contracts or data residency.',
        ],
        weight: 1.1,
      },
      {
        id: 'cloud-delivery',
        sectionId: 'cloud',
        kind: 'question',
        title: 'Safe delivery and operations',
        prompt:
          'Describe a Terraform and CI/CD setup that promotes this system across environments and can recover from a failed release.',
        followUps: [
          'What belongs in reusable modules, environment configuration, and secret stores?',
          'How do you handle database changes and backward compatibility during rolling deployment?',
          'Which SLOs and alerts would wake someone up—and which should not?',
        ],
        strongSignals: [
          'Uses reviewed plans, remote locked state, least-privilege pipelines, immutable artifacts, and environment promotion.',
          'Explains expand-contract migrations, canary or blue-green deployment, health probes, and rollback limits.',
          'Defines user-impacting SLIs and actionable burn-rate alerts rather than raw infrastructure noise.',
        ],
        warningSigns: [
          'Treats Terraform rollback as automatically safe for stateful resources.',
          'Builds a different artifact for each environment.',
          'Alerts on every exception or CPU spike without an SLO.',
        ],
        weight: 1.2,
      },
    ],
  },
  {
    id: 'ai',
    code: 'F',
    title: 'Agentic AI and RAG',
    minutes: 8,
    items: [
      {
        id: 'ai-rag-pipeline',
        sectionId: 'ai',
        kind: 'question',
        title: 'Design a trustworthy RAG pipeline',
        prompt:
          'Design a RAG assistant for insurance staff answering questions from policies, claim files, and internal procedures. Walk through ingestion, retrieval, generation, citations, permissions, and evaluation.',
        followUps: [
          'How do chunking, overlap, metadata, embeddings, hybrid search, filtering, and reranking affect retrieval quality?',
          'How do document-level permissions survive indexing and retrieval in a multi-tenant system?',
          'How would you distinguish retrieval failure, context failure, and model-generation failure?',
        ],
        strongSignals: [
          'Starts from user tasks, corpus structure, freshness, access controls, and measurable quality requirements.',
          'Uses metadata-aware or hybrid retrieval and reranking where justified rather than relying only on vector similarity.',
          'Requires citations, source traceability, abstention, and permission filtering before context reaches the model.',
          'Evaluates retrieval recall/precision separately from groundedness, answer quality, latency, and cost.',
        ],
        warningSigns: [
          'Claims RAG prevents hallucinations or removes the need for evaluation.',
          'Chooses chunk size, embedding model, or vector database by default with no corpus-specific testing.',
          'Filters protected documents after generation instead of before retrieval.',
          'Tests only with a few hand-picked happy-path questions.',
        ],
        weight: 1.4,
      },
      {
        id: 'ai-langchain-langgraph',
        sectionId: 'ai',
        kind: 'question',
        title: 'Use LangChain and LangGraph deliberately',
        prompt:
          'A team proposes a LangChain/LangGraph agent that reads a claim, checks policy coverage, requests missing information, and drafts a recommendation. Design the orchestration and explain why it should or should not be an agent.',
        followUps: [
          'Which steps should be deterministic code, a chain, a tool call, or a state-graph node?',
          'How do state, checkpointing, retries, timeouts, structured output, and human approval work?',
          'How would a .NET API invoke or host this workflow without coupling core claim processing to framework-specific agent code?',
        ],
        strongSignals: [
          'Uses an explicit graph or workflow for known business steps and limits free-form agent choice to genuine uncertainty.',
          'Defines typed state, structured outputs, idempotent tools, checkpoints, transition rules, and resumable human-in-the-loop states.',
          'Keeps LangChain/LangGraph behind an application boundary with versioned contracts, observability, and failure handling.',
          'Can explain when plain application code or a durable workflow engine is simpler and safer.',
        ],
        warningSigns: [
          'Uses an autonomous agent for a fixed sequence solely because the framework supports tools.',
          'Lets model text control workflow transitions without schema validation.',
          'Cannot explain persistence, retry behavior, duplicate tool calls, or interrupted execution.',
          'Treats framework memory as authoritative business state.',
        ],
        weight: 1.4,
      },
      {
        id: 'ai-autonomous-agents',
        sectionId: 'ai',
        kind: 'question',
        title: 'Control autonomous agents in production',
        prompt:
          'You must deploy an autonomous support agent that can search customer data, create tickets, and propose account actions. Define the safety boundary, operating limits, and production evidence required before granting autonomy.',
        followUps: [
          'How do you defend tools and retrieved content against prompt injection and data exfiltration?',
          'How do you constrain permissions, iterations, token spend, side effects, and escalation?',
          'What traces, evaluations, red-team cases, and business metrics would you monitor?',
        ],
        strongSignals: [
          'Uses least-privilege tools, explicit allowlists, tenant-scoped authorization, input/output validation, and confirmation for consequential actions.',
          'Treats retrieved content as untrusted data and separates instructions from tool arguments and policy.',
          'Applies step, time, cost, and recursion budgets with kill switches, audit trails, and human escalation.',
          'Evaluates task success, unsafe actions, groundedness, regressions, latency, and cost using versioned datasets and production feedback.',
        ],
        warningSigns: [
          'Relies primarily on a system prompt to enforce security.',
          'Gives broad database or cloud credentials directly to the model runtime.',
          'Adds multiple agents without proving that specialization improves quality or reliability.',
          'Cannot define a stopping condition, failure state, rollback path, or human override.',
        ],
        weight: 1.5,
      },
    ],
  },
  {
    id: 'coding',
    code: 'G',
    title: 'Hands-on coding',
    minutes: 11,
    items: [
      {
        id: 'coding-idempotency',
        sectionId: 'coding',
        kind: 'coding',
        title: 'Implement an idempotent command handler',
        prompt:
          'Ask the candidate to improve this handler. It must reject invalid input, honor cancellation, avoid duplicate claim creation under concurrent retries, and remain testable. They may write compilable code or precise pseudocode.',
        code: `public async Task<Claim> Handle(CreateClaim command)
{
    var existing = await db.Claims
        .FirstOrDefaultAsync(x => x.RequestId == command.RequestId);

    if (existing != null) return existing;

    var claim = new Claim(command.RequestId, command.CustomerId);
    db.Claims.Add(claim);
    await db.SaveChangesAsync();
    await bus.Publish(new ClaimCreated(claim.Id));
    return claim;
}`,
        followUps: [
          'Ask them to identify the race condition before writing code.',
          'Require a database-level uniqueness guarantee and an explicit duplicate path.',
          'Ask how event publication becomes reliable and request two focused tests.',
        ],
        strongSignals: [
          'Adds boundary validation, CancellationToken propagation, and an invariant enforced by a unique index.',
          'Handles the uniqueness race deliberately instead of relying on the initial read.',
          'Uses an outbox in the same transaction and proposes concurrency plus cancellation tests.',
          'Keeps infrastructure details from dominating the domain behavior.',
        ],
        warningSigns: [
          'Solves concurrency with an in-memory lock or static dictionary.',
          'Catches every exception and returns the existing record without checking the cause.',
          'Publishes before commit or claims the broker/database operation is atomic.',
          'Writes extensive abstraction with no working correctness path.',
        ],
        weight: 1.8,
      },
      {
        id: 'coding-solid-refactor',
        sectionId: 'coding',
        kind: 'coding',
        title: 'Refactor toward SOLID boundaries',
        prompt:
          'Optional alternative: refactor this service so adding a notification channel does not require changing the workflow, external dependencies are testable, and validation remains explicit. Ask the candidate to stop when the design is sufficient.',
        code: `public class NotificationService
{
    public void Send(string channel, string recipient, string message)
    {
        if (string.IsNullOrWhiteSpace(recipient))
            throw new Exception("Invalid recipient");

        if (channel == "email")
            new SmtpClient().Send(recipient, message);
        else if (channel == "sms")
            new SmsGateway().Send(recipient, message);

        File.AppendAllText("audit.txt",
            $"{DateTime.Now}:{channel}:{recipient}\\n");
    }
}`,
        followUps: [
          'Ask which responsibilities and change reasons are mixed together.',
          'Require a design that supports another channel without editing the orchestration service.',
          'Ask for two tests and one example of an abstraction they deliberately would not add.',
        ],
        strongSignals: [
          'Separates orchestration, channel delivery, validation, time, and audit persistence at meaningful boundaries.',
          'Uses dependency injection and a strategy or keyed lookup without a growing conditional chain.',
          'Preserves useful domain errors and avoids catch-all exception handling.',
          'Applies SOLID proportionately rather than producing one-line interfaces and factories everywhere.',
        ],
        warningSigns: [
          'Only moves each branch into another method while preserving hard-coded construction.',
          'Introduces a service locator or resolves dependencies from a global container.',
          'Adds many layers but cannot demonstrate easier change or testing.',
        ],
        weight: 1.5,
        optional: true,
      },
      {
        id: 'coding-async-resources',
        sectionId: 'coding',
        kind: 'coding',
        title: 'Repair async and resource-management bugs',
        prompt:
          'Optional alternative: identify the correctness and scalability problems, then implement the smallest safe version with cancellation and bounded concurrency.',
        code: `public List<string> DownloadAll(IEnumerable<string> urls)
{
    var results = new List<string>();

    urls.ToList().ForEach(async url =>
    {
        var client = new HttpClient();
        var body = client.GetStringAsync(url).Result;
        results.Add(body);
    });

    return results;
}`,
        followUps: [
          'Ask why the method can return before downloads finish and why failures may disappear.',
          'Require a Task-based signature, CancellationToken, shared HttpClient, and an explicit concurrency limit.',
          'Ask how ordering, partial failure, retries, and tests should be handled.',
        ],
        strongSignals: [
          'Removes async void and blocking waits, returns Task, and awaits all tracked work.',
          'Uses IHttpClientFactory or an owned reusable HttpClient rather than one client per request.',
          'Bounds concurrency and keeps shared mutation safe or avoids it by returning per-task results.',
          'Propagates cancellation and makes an explicit choice about aggregate versus partial failure.',
        ],
        warningSigns: [
          'Wraps the entire method in Task.Run or adds locks without fixing task lifetime.',
          'Uses an unbounded Task.WhenAll for an arbitrary input set without discussing dependency limits.',
          'Swallows network exceptions or returns an apparently successful partial list.',
        ],
        weight: 1.5,
        optional: true,
      },
    ],
  },
  {
    id: 'design',
    code: 'H',
    title: 'System design',
    minutes: 8,
    items: [
      {
        id: 'design-claims-platform',
        sectionId: 'design',
        kind: 'design',
        title: 'Design a resilient claims ingestion platform',
        prompt:
          'Design a multi-tenant claims platform that accepts APIs and document uploads, validates and enriches claims asynchronously, serves a React/Angular operations UI, sends events to analytics, and produces AI-assisted summaries. Target 2 million claims per day, regional resilience, auditability, and Azure or GCP deployment.',
        followUps: [
          'Start with APIs, trust boundaries, data ownership, and the synchronous versus asynchronous split.',
          'Add failure handling, idempotency, backpressure, replay, and a zero-downtime schema change.',
          'Map the design to both Azure and GCP services, then explain which parts should remain cloud-neutral.',
          'Cover tenant isolation, encryption, retention, observability, cost, and disaster recovery.',
        ],
        strongSignals: [
          'Clarifies requirements and makes explicit capacity, consistency, RTO/RPO, and compliance assumptions.',
          'Creates bounded services and durable asynchronous workflows with idempotent processing and operational recovery.',
          'Keeps analytics and AI off the critical transaction path and provides graceful degradation.',
          'Maps capabilities rather than forcing identical service names across clouds.',
          'Explains security, tenant isolation, audit trails, deployment, telemetry, and cost trade-offs.',
        ],
        warningSigns: [
          'Draws many services before clarifying requirements or data flow.',
          'Has no answer for duplicates, poison messages, partial failure, or replay.',
          'Uses multi-cloud as active-active by default without addressing data consistency and operational cost.',
          'Treats AI output as authoritative or sends unrestricted documents to a model endpoint.',
        ],
        weight: 2,
      },
    ],
  },
  {
    id: 'decision',
    code: 'I',
    title: 'Hiring decision',
    minutes: 2,
    items: [
      {
        id: 'decision-summary',
        sectionId: 'decision',
        kind: 'decision',
        title: 'Make the evidence explicit',
        prompt: '',
        followUps: [
          'What is the strongest evidence that this person operates at senior level?',
          'Which claimed skill remained unverified or contradicted?',
          'Would you trust this person to lead a production incident and explain the trade-offs afterward?',
          'What onboarding or role constraint would be required for success?',
        ],
        strongSignals: [],
        warningSigns: [],
        weight: 0,
      },
    ],
  },
]
