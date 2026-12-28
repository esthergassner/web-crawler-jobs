# Requirements

Our own-words checklist of the assignment. Tick an item only after seeing it work.

- Assessment received at: 2026-12-28 09:38 (US Eastern)
- Submission due at: 14:08; aim for 13:53

## Required

### Services

- [x] R1. Crawl API and Crawl Worker run as separate processes
- [x] R2. The API creates jobs and serves status, results and history
- [x] R3. The worker fetches pages, extracts links, calculates metrics and updates job progress and state
- [x] R4. The two communicate through RabbitMQ or Kafka
- [x] R5. Jobs, pages and edges (parent to child) are stored in a SQL database

### Job lifecycle and API

- [x] R6. A job has a GUID id, input URL, status, created/started/completed times and an optional failure reason
- [x] R7. Statuses: Pending, Running, Completed, Failed, Canceled
- [x] R8. Create a job from `{ url, maxDepth? }`, returning `{ jobId }`; depth defaults to 2
- [x] R9. Read a job's status and summary
- [x] R10. Read the result as a tree
- [x] R11. List jobs in pages, newest first

### Crawling

- [x] R12. Only HTML pages are crawled
- [x] R13. Each page records its absolute URL, outgoing links and Domain Link Ratio
- [x] R14. Relative links are resolved
- [x] R15. Fragments are ignored when normalizing URLs
- [x] R16. A normalized URL is processed only once per job
- [x] R17. There is a page limit per job, with a sensible default
- [x] R18. HTTP requests have timeouts and retries

### Domain Link Ratio

- [x] R19. Ratio = links staying on the starting URL's host / all outgoing links (we also accept the `www` form of the host, see DECISIONS.md)
- [x] R20. `mailto:`, `tel:` and other non-HTTP(S) links are not counted
- [x] R21. A page with no outgoing links has a ratio of 0

### Messaging

- [x] R22. Delivering the same message twice creates no duplicate pages or edges
- [x] R23. Transient failures are retried
- [x] R24. Poison messages go to a dead-letter queue

### React UI

- [x] R25. Start Crawl: URL, optional depth; submitting opens Job Details
- [x] R26. Job Details: id, status, timestamps, and progress that updates until the job ends
- [x] R27. Job Details: tree with each page's ratio once completed
- [x] R28. History: previous jobs with status and times; clicking one opens it
- [x] R29. Clear loading and error states

### Quality

- [x] R30. Unit tests for URL normalization (including relative links and fragments)
- [x] R31. Unit tests for the ratio calculation
- [x] R32. An integration-style test using local HTML files (recommended)
- [x] R33. Structured logs that include the job id or a correlation id
- [x] R34. Health endpoints on the API and the worker
- [x] R35. API, domain and infrastructure code are kept apart, with clear names, small methods and clear error handling

### Delivery

- [x] R36. `docker-compose.yml` runs the API, worker, database and broker
- [x] R37. README: how to run locally
- [x] R38. README: main architecture choices, assumptions, trade-offs and known limitations
- [x] R39. README: message schema, idempotency, retry policy (what counts as transient) and dead-letter handling
- [x] R40. README: what was built first, what was cut and what comes next, with reasons

## Technical constraints (languages, frameworks, tools)

- [x] T1. .NET 8 and ASP.NET Core REST API
- [x] T2. React
- [x] T3. RabbitMQ or Kafka
- [x] T4. Any SQL database, with thought given to performance

## Optional / bonus

- [x] O1. Cancel a job
- [x] O2. GitHub Actions: build and test
- [ ] O3. Live updates instead of polling (stretch). Not merged on purpose; a working version is in [pull request 2](https://github.com/esthergassner/web-crawler-jobs/pull/2)

## Submission rules

The open items are completed by the submission email itself.

- [ ] S1. Send a link to the repo (or a ZIP) before the deadline
- [x] S2. It runs on the reviewer's own machine (checked by following the README from a fresh download)
- [ ] S3. Send a summary: what was built, choices made, trade-offs and priorities
- [ ] S4. Reply with interview availability for next week

## Open questions and assumptions

None open. How unclear parts were read is logged in [DECISIONS.md](DECISIONS.md).
