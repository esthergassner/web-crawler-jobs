# Web crawler

Enter a website's address, and a background worker crawls it. The UI shows progress, then a tree of the pages it found with each page's **Domain Link Ratio**: the share of a page's links that stay on the same site.

Built with .NET 8, RabbitMQ, PostgreSQL and React.

## How to run

You need [Docker Desktop](https://www.docker.com/products/docker-desktop/), or Docker with Compose v2. .NET, Node.js, PostgreSQL and RabbitMQ don't have to be installed, because they run inside Docker.

1. Open Docker Desktop and wait until its engine is running.
2. Open a terminal: **PowerShell** on Windows, or **Terminal** on a Mac.
3. Run these commands, which are the same on both:

   ```
   git clone https://github.com/esthergassner/web-crawler-jobs.git
   cd web-crawler-jobs
   cp .env.example .env
   docker compose up --build
   ```

4. When the services are running, open **http://localhost:3000**. The first start takes a few minutes, because Docker downloads the images.

Without Git, choose **Code > Download ZIP** on the GitHub page, unzip it, and run the last two commands in that folder.

Good sites to try are `https://books.toscrape.com` and `https://quotes.toscrape.com`, which exist for practicing with crawlers.

| Address | What it is |
|---|---|
| http://localhost:3000 | The app |
| http://localhost:8080/health | The API's health |
| http://localhost:15672 | RabbitMQ's own screens. User `crawler`, password from `.env` |

- **Stop:** `docker compose down`. Add `-v` to delete the saved data as well.
- **Windows Command Prompt:** use `copy` instead of `cp`, or use PowerShell.
- **Mac with Apple Silicon:** no extra settings should be needed, but I couldn't test it.
- **A port is already in use:** change it in `.env`.
- **Crawling a site on your own computer or network:** this is blocked by default. Set `ALLOW_PRIVATE_ADDRESSES=true` in `.env` and run `docker compose up -d`. Use `http://host.docker.internal:<port>` for your own computer, because `localhost` means the container itself.
- **More workers:** `docker compose up -d --scale worker=4`.
- **Settings:** passwords are in `.env`. The services read their connection strings from the environment variables `ConnectionStrings__Database` and `ConnectionStrings__RabbitMq`, set in `docker-compose.yml`. The page limit, time limit and number of attempts are in `src/Crawler.Worker/appsettings.json`; after changing them, run `docker compose up --build` again. If you change a password after the first start, run `docker compose down -v` first, because the database and RabbitMQ keep the old one.

## How to test

You need the .NET 8 SDK, and Docker has to be running: some tests start a real PostgreSQL and RabbitMQ.

```
dotnet test
```

GitHub Actions runs all tests and builds the UI on every push to `main` and every pull request.

There are fast tests of the rules (URL normalization, link extraction, the ratio, crawl order, redirects), and integration tests. The main integration test starts the real API and worker, crawls the small website in `tests/Crawler.Tests/Site`, and compares the whole tree and every ratio with the expected result.

## Design

```mermaid
flowchart LR
    UI[React UI] -->|requests| API[Crawl API]
    API -->|crawl this job| MQ[[RabbitMQ]]
    MQ --> W[Workers]
    W -->|download pages| Site((Website))
    API <--> DB[(PostgreSQL)]
    W <--> DB
```

1. The API saves a job as Pending together with its message, and returns the job id straight away. A background task in the API then puts the message on the queue (an *outbox*).
2. A worker takes the message and crawls the site level by level, saving each page as it goes.
3. The UI keeps a connection to the API open and receives live progress (server-sent events), then shows the tree.

The API and workers share only the queue and the database, so either can restart without breaking the other.

| Project | Contains |
|---|---|
| `Crawler.Domain` | The rules: URLs, links, ratio, crawl order. No database, network or queue code |
| `Crawler.Infrastructure` | PostgreSQL (EF Core), RabbitMQ, downloading pages |
| `Crawler.Api` | REST API |
| `Crawler.Worker` | Listens to the queue and runs jobs |
| `web` | React UI |

### API

| Request | Result |
|---|---|
| `POST /api/jobs` with `{ "url": "https://example.com", "maxDepth": 2 }` | `202` and `{ "jobId": "…" }`. `maxDepth` is optional, 0 to 5 |
| `GET /api/jobs/{id}` | Status, times, failure reason and page counts |
| `POST /api/jobs/{id}/cancel` | `204`, `409` if the job has already finished, or `404` if it doesn't exist |
| `GET /api/jobs/{id}/events` | Live updates (server-sent events): the same JSON as `GET /api/jobs/{id}`, now and after each change, until the job has finished |
| `GET /api/jobs/{id}/tree` | The pages as a tree |
| `GET /api/jobs?page=1&pageSize=20` | History, newest first |

### Main choices

The full list, with alternatives and trade-offs, is in [docs/DECISIONS.md](docs/DECISIONS.md).

- **One message per job, not per page.** It is easy to know when a job is finished and to enforce the page limit. One job can't be split between workers, but with a 200-page limit it doesn't need to be.
- **RabbitMQ, not Kafka.** This is a work queue. RabbitMQ confirms each message and has dead-lettering built in.
- **PostgreSQL.** A small download that runs natively on Intel and Apple Silicon computers.
- **Private and local network addresses are blocked.** Otherwise anyone could use the crawler to reach internal services, such as the database (server-side request forgery, SSRF). The check is made on the IP address at the moment of connecting, because any website name can lead to a private address.
- **Crawling level by level.** If the page limit cuts a crawl short, the pages nearest the start are the ones that were crawled. Up to 5 pages are downloaded at once, but they are always saved in the same order, so results don't depend on timing.

### Database

- **Jobs**, **Pages** (one row per address visited in a job), **Edges** (one row per link on a page) and **OutboxMessages** (messages waiting to be sent). Each page points to the page where it was first found, which gives the tree.
- The tree is read from Pages alone, without touching Edges, the largest table. Link counts and the ratio are stored on the page.
- A unique index on job and address blocks duplicate pages, and also finds a job's pages quickly. History has its own index, newest first.
- Measured: with 1 million pages, reading one job's pages took 0.4 ms. With 5,000 jobs, a page of History took 0.02 ms.

## Messaging

### Message

```json
{ "messageId": "guid", "jobId": "guid", "createdAt": "2026-12-28T15:00:00+00:00" }
```

It holds only the job's id. The address and depth stay in the database, so there is one source of truth.

### Sending messages

The API saves the job and its message to the database in one transaction. A background task sends waiting messages every second, and deletes each one after RabbitMQ confirms it. If RabbitMQ is down or the API crashes, the message is sent later.

### Duplicate messages

RabbitMQ delivers each message *at least* once, so the same job can arrive twice. That is safe:

- **Finished jobs are ignored.** Every status change has a condition, such as "Completed, but only if it is still Running".
- **Saved pages are reused.** A repeated job reads them from the database and downloads only what is missing.
- **The database refuses duplicates,** with unique keys on job + address and on page + link. This holds even when two workers run the same job at the same moment.

### Retries

| Level | What is retried | How |
|---|---|---|
| Downloading a page | No answer, dropped connection, timeout, status 408, 429 or 5xx | 2 retries, after 1 and 2 seconds. Each attempt has 10 seconds |
| Running a job | Any unexpected failure, such as a lost database connection | The message waits 10 seconds in `crawl-jobs.retry`. After 5 attempts the job is marked Failed |

A status such as 404 is not retried, because it won't change. One broken page doesn't fail the job, unless it is the starting page. While the database is down, attempts can't be counted, so the job is retried until it is back.

### Dead-letter queue

`crawl-jobs.dead` receives messages that are unreadable, name an unknown job, or belong to a job that used up its 5 attempts. Nothing reads this queue. Look at it in RabbitMQ's screens, under Queues.

## Assumptions

- **"Starting domain" ignores a leading `www.`** The assignment defines it as the host of the starting address, so this is a deliberate difference: `example.com` and `www.example.com` count as the same site. Many sites redirect between the two, and an exact match could end the crawl after one page. A ratio can therefore be higher than with an exact match. Other subdomains count as external.
- **Depth:** the starting page is depth 0, so the default of 2 means the starting page and two levels of links.
- **External links are counted but not visited.**
- **A repeated link counts once per page.** The ratio then always matches the saved links.
- **A link to the same page,** such as `#top`, counts as an internal link.
- **If the starting address redirects to another site, the job fails** and names that site.

## What I built first, what I cut, and what's next

**First:** the URL and ratio rules with their tests, because everything depends on them being right. Then the complete path from API to database, before adding failure handling and the UI. That way there was always a working system.

**After everything required worked:** canceling a job, GitHub Actions, blocking private addresses, downloading pages ahead, and the outbox. Cancel and GitHub Actions are optional items in the assignment. I added the others because testing showed a security gap and slow crawls, and because a crash could leave a job waiting forever.

**Cut:**

- **Progress events from the worker:** the browser gets live updates, but the API finds the changes by checking the database every half second. Having the worker publish them would avoid that, with more parts to build and test.
- **Reading `robots.txt`, pages built by JavaScript, and sign-in:** not required, and each would take real time.

**Next, with more time:**

- An alert when a message reaches the dead-letter queue.
- Sign-in, so that users see only their own jobs.
- Automatic deletion of old jobs.
- Moving to a supported .NET version. .NET 8 is what the assignment asks for, but Microsoft's support for it ended in November 2026.

## Known limitations

- **There is no sign-in or limit on how many jobs someone can create.** Don't put it on a public server like this.
- **Crawl speed depends on the website.** 200 pages took about 3 seconds on a fast site, and up to 83 seconds on a slow one.
- **`robots.txt` is ignored,** and a site gets up to 5 requests at once.
- **A very slow site can run out of time.** A page that never answers takes about 33 seconds, and a job is marked Failed after 20 minutes. The pages found until then are still shown.
- **Pages with tens of thousands of links are slow to save.** 200 pages with 1,000 links each took 14 seconds in a test.
- **After canceling,** the page being downloaded can still be saved. The open screen shows it only after a reload.
- **Links longer than 2,000 characters are left out,** also from the ratio.
- **Whole web addresses are saved and logged,** including any private codes in them, such as `?token=…`. User names and passwords are removed.
- **Docker's log files have no size limit.**
- **Restarting a worker during a crawl** uses up one of the job's 5 attempts.
- **Some pages are seen differently than in a browser:** links added by JavaScript are missed, redirects made by HTML or JavaScript aren't followed, and an older text encoding is recognized only if the server names it, not the page. Links with non-English letters on such pages can come out wrong.
- **A site that sets a cookie and redirects to the same page** fails with "It redirects to a page that was already visited", because the crawler doesn't keep cookies.
- **Changing the 10-second retry wait** means deleting the `crawl-jobs.retry` queue first, because RabbitMQ doesn't allow an existing queue to be changed.
- **Tested on Windows with Docker Desktop.** The automated tests also run on Linux, in GitHub Actions. I couldn't test on a Mac.

I used AI assistance (Claude Code) throughout, as the assignment recommends.
