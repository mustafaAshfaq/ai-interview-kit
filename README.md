# Senior .NET Full-Stack Interview Kit

A browser-based 60-minute interview cockpit for assessing senior .NET candidates with deep frontend, Azure, GCP, RAG, and agentic AI experience.

## Included

- Profile-claim verification prompts
- C# fundamentals, CLR, async, OOP, and SOLID assessment
- .NET and distributed-systems assessment
- Deep React and Angular questions
- Balanced Azure/GCP and delivery coverage
- LangChain, LangGraph, RAG, autonomous-agent safety, and AI evaluation questions
- Three hands-on coding exercises covering idempotency, SOLID refactoring, and async/resource safety
- Multi-cloud system-design scenario
- Evidence notes, 1-5 scoring, timer, and weighted recommendation
- Automatic local-browser persistence and printable summary

## Run locally

```powershell
npm install
npm run dev
```

## Validation

```powershell
npm run lint
npm run build
```

## Authenticated local preview

The opt-in Keycloak-backed preview is local-only and synthetic-data-only. See
[the bootstrap and security notes](docs/local-authenticated-preview.md).
