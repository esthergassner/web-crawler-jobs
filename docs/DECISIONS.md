# Decisions

One short entry per significant choice, added when it is made.

## How we read the unclear parts of the assignment

- **Depth:** the starting page is depth 0, so the default of 2 means the starting page plus two levels of links.
- **Repeated links:** a page linking to the same normalized URL several times counts as one outgoing link. The ratio then always matches the stored edges, which are unique, and a repeated menu link can't skew it.
- **Links to the same page:** a link such as `#top` counts as an internal link. The assignment says to ignore the fragment, not the link.
- **`http` and `https`, or `www` and non-`www`:** these are the same site but separate pages, because a server can return different content for each. When one redirects to the other, the crawler should recognize the page it has already visited.
- **Ports:** `example.com:8080` is the same site as `example.com`, because a host doesn't include the port.
- **What counts as a link:** anything clickable (`<a>` and `<area>`), including links to PDFs and images. "HTML only" limits what is crawled, not what is counted. Files the page only loads, such as images, stylesheets and iframes, don't count.
- **Starting URL redirects to another site:** the job fails with a message naming the other site. The assignment ties the starting domain to the initial URL, so we don't switch to the new one.
- **Address typed without `http://` or `https://`:** rejected with a clear message. Guessing would fail on sites that support only one of them.
- **Tree:** a page can be linked from many pages but appears once in the tree, under the page where it was first found. All the other links are still stored as edges.
- **Page limit:** a worker setting (default 200), not part of the create request, because the assignment's request has only a URL and a depth.
- **What the limit counts:** every address visited counts toward the 200, including failed pages and files that turn out not to be HTML, because each one costs a request.
- **Failed pages:** one broken page does not fail the job. If the starting page can't be crawled, the job fails.
- **Trailing slash:** `/about` and `/about/` are treated as different pages, because a server may treat them differently.
- **Very long links:** links over 2,000 characters are ignored, because the database can't index text of unlimited length.

## One message per crawl job

- **Choice:** one RabbitMQ message means "crawl this job". One worker handles the whole job and saves page by page.
- **Why:** it is easy to know when a job is finished and to enforce the page limit. After a crash, the repeated message continues from the saved pages.
- **Alternatives considered:** one message per page. It lets workers share a job, but needs a shared counter to detect the end, protection for the page limit, and handling for follow-up messages lost in a crash.
- **Trade-offs:** a single job can't be split between workers. Many jobs can still run at once by adding workers.
- **Would change if:** jobs grew to many thousands of pages.

## RabbitMQ

- **Choice:** RabbitMQ rather than Kafka.
- **Why:** this is a work queue, and RabbitMQ has per-message confirmation and dead-lettering built in.
- **Trade-offs:** old messages can't be replayed. We don't need that, because the database is the source of truth.
- **Would change if:** several systems needed to read a history of crawl events.

## PostgreSQL

- **Choice:** PostgreSQL rather than SQL Server.
- **Why:** it is a smaller download for a reviewer and runs natively on both Intel and Apple Silicon machines.
- **Trade-offs:** none that matter here. EF Core hides most of the differences.
- **Would change if:** the company already ran SQL Server.

## Only the starting site is crawled

- **Choice:** links to other sites are saved and counted in the ratio, but not visited.
- **Why:** the page limit is spent on the site the user asked about.
- **Alternatives considered:** following every link. External pages would mostly have ratios near 0 and could use up the limit.

## `www.example.com` and `example.com` are the same site

- **Choice:** a leading `www.` is ignored when deciding whether a link is internal. Other subdomains are external.
- **Why:** many sites redirect between the two. Comparing hosts exactly could end the crawl after one page.
- **Alternatives considered:** the exact host for the ratio, with the `www` rule only for crawling. That is more literal, but adds a second rule, and we would crawl pages that the ratio calls external.
- **Trade-offs:** a deliberate departure from the assignment, which defines the starting domain as the host of the URL. If a page on `example.com` links only to `www.example.com`, the literal ratio is 0 and ours is 1.

## Database tables

- **Choice:** three main tables. Jobs; Pages (one row per visited address); Edges (one row per link on a page). Each page points to the page where it was first found, and that forms the tree. A small fourth table holds messages waiting to be sent (see "Saving a job and queuing its message").
- **Why:** the tree can be read with one query on Pages, without touching the much larger Edges table. Edges still keep every parent-to-child link.
- **Duplicates:** the database blocks them with a unique index on job + address, and a key on page + link address. This holds even if two workers process the same message at once.
- **Link counts and ratio are stored on the page** rather than recalculated from Edges on every read. They can't go out of date, because a page is written once.
- **Trade-offs:** an edge stores its target as an address, not a page id, because many targets are never visited. This repeats text and takes more space.
- **Would change if:** jobs became much larger. Storing each address once and referring to it by id would save space.

## Saving a job and queuing its message

- **Choice:** an outbox. The API saves the job and its message to the database together, and a background task in the API sends waiting messages to RabbitMQ every second.
- **Why:** a job can't be left without a message. If RabbitMQ is down or the API crashes, the message is still in the database and is sent later.
- **Alternative:** publishing right after saving the job, which we did at first. It needs less code, but a crash between the two steps left a job Pending forever.
- **A message can be sent twice,** if the API stops after RabbitMQ confirmed it but before it was deleted, or if several API instances run. The worker already handles repeated messages.
- **Trade-offs:** one more table and background task, and a crawl starts up to a second later. While RabbitMQ is down, users see "Waiting for a worker" and not an error, but `/health` reports the problem.
- **Would change if:** we ran many API instances. They would then have to divide the messages, to avoid sending most of them twice.

## API limits

- **Choice:** depth can be 0 to 5, and history returns at most 100 jobs per page.
- **Why:** the assignment sets no upper limits, and without them one request could ask for a huge amount of work.

## Downloading pages

- **Choice:** each attempt has 10 seconds, including the download itself, and there are 2 retries after waits of 1 and 2 seconds.
- **What is retried:** no answer, a dropped connection, a timeout, and statuses 408, 429 and 5xx. Others, such as 404, won't change, so they aren't retried.
- **Size limit:** a page over 2 MB counts as failed. Cutting it short would give a wrong ratio. It also keeps out pages with a huge number of links: saving 100,000 took 30 seconds.
- **Why Polly.Core rather than the HTTP resilience package:** that package's timeout stops once the headers arrive, so a page that stalls halfway could hang. Here the retry and timeout wrap the whole download.
- **Trade-offs:** a server's `Retry-After` header is ignored, because it can ask for a wait of an hour.

## Crawl order and redirects

- **Order:** pages are visited level by level (breadth-first) and handled one at a time. When the page limit is reached, the pages closest to the start have been crawled, and each page is found by the shortest route.
- **Redirects:** the downloader only reports a redirect, and the crawler decides whether to follow it. This keeps us off other sites and avoids downloading the same page twice. At most 10 in a row are followed.
- **Why not use .NET's automatic redirects:** they would download a page on another site before we could stop them, and they won't go from `https` to `http`.
- **Reasons are saved:** each failed or skipped page stores why, so a failed job can explain itself.

## Changing a job's status

- **Choice:** each change is one update with a condition, such as "mark Completed, but only if it is still Running".
- **Why:** otherwise the last save wins. In a test, a canceled job turned into Completed when the worker finished a moment later.
- **Running jobs may start again:** the previous worker may have crashed. Two workers can therefore run the same job at once, which is wasteful but harmless, because the database refuses duplicates.
- **Time limit:** a crawl fails after 20 minutes. RabbitMQ gives up on an unconfirmed message after 30, so ours must be shorter.

## Listening to the queue

- **Choice:** a worker takes one message at a time and confirms it only after the job has finished.
- **Why:** if the worker or RabbitMQ stops during a crawl, the message is delivered again and the job finishes. Tested by killing the worker and by restarting RabbitMQ during a crawl.
- **Losing the connection stops the crawl:** RabbitMQ will deliver the message again, so carrying on would do the work twice.
- **Trade-offs:** one worker runs one job at a time, so other jobs wait. Starting more workers fixes that without a code change.

## Running with Docker Compose

- **Two workers by default:** each runs one job at a time, so a second user doesn't have to wait. More can be added with one number.
- **Each worker is limited to 1 GB of memory:** a small page built to be hostile made the HTML parser use 4 GB. The limit protects the rest of the computer.
- **Passwords come from a `.env` file that isn't committed.** The database can't be reached from outside Docker, and the other ports only from the same computer.
- **Seen on a real site:** one test site redirects some `https` pages to `http`, so 2 of its 151 pages were crawled once under each. This follows from treating the two as separate pages.

## Retrying a job

- **Choice:** any unexpected failure is treated as temporary. The message waits 10 seconds in the retry queue, then the job runs again. After 5 attempts the job is marked Failed and its message goes to the dead-letter queue.
- **Never retried:** messages that can't work, because they are unreadable or name an unknown job. They go straight to the dead-letter queue.
- **Attempts are counted in the database, when a job starts:** a crash can't report itself, so counting failures afterwards would miss it. RabbitMQ's own delivery limit was the alternative, but the job would have stayed Running.
- **When the database is down,** attempts can't be counted, so the message keeps being retried until it is back. Tested with a one-minute outage during a crawl.
- **Trade-offs:** restarting the workers or RabbitMQ during a crawl also uses up an attempt.

## Resuming an interrupted job

- **Choice:** a repeated job follows the same path from the start, but reads saved pages from the database instead of downloading them. Only the missing pages are downloaded.
- **Why:** there is no separate "where was I" record to keep correct. The saved pages are the record.
- **Tested** by interrupting a small crawl at every possible point and comparing each result with an uninterrupted crawl.
- **Trade-offs:** pages that failed before the interruption aren't tried again.

## Health checks and logs

- **Health:** `/health` on the API checks the database and RabbitMQ. On a worker it checks the database and that the worker is really listening, because it can be connected to RabbitMQ and still receive nothing.
- **Logs:** .NET's built-in JSON format, one object per line. While a worker runs a job, every line includes the job id and message id. The API logs the same ids when it creates and queues a job, so one search follows a job through both services. Failed jobs are logged as warnings.
- **Why not Serilog or OpenTelemetry:** the built-in logger already does what is required.
- **Would change if:** there were more services, or a central place to send logs and traces to.

## User interface

- **Choice:** React with Vite and React Router, and no other libraries. The Job Details screen receives live updates through server-sent events (SSE) until the job has finished.
- **Why SSE rather than SignalR:** updates go only from the server to the browser. SSE is plain HTTP and built into browsers, so it needs no extra library.
- **Trade-off, the server still polls:** for each open Job Details screen, the API checks the database every half second and sends the job if it changed. This moves the polling from the browser to the API; it doesn't remove it. The fuller option is for the worker to publish progress events, which the API passes on. We would do that if many people watched jobs at the same time.
- **When the connection drops:** the screen keeps the last known status, loads the job again after 2 seconds and reconnects. If only the live connection fails, this repeated loading still keeps the screen up to date.
- **Limit:** over HTTP/1.1 a browser allows about 6 connections to one address, so with 6 unfinished jobs open in separate tabs, further requests wait. HTTP/2 would solve it, but browsers need HTTPS for that.
- **Partial results are shown:** a failed job still shows the pages found before it stopped, and a crawl cut short by the page limit says so. Otherwise the screen would suggest that the result is complete.
- **Trade-offs:** the progress bar shows activity but no percentage, because the total isn't known until the crawl ends.
- **One address for the UI and API:** nginx serves the UI and passes `/api` on to the API, so no cross-site (CORS) settings are needed.
- **History refreshes every 2 seconds while a job on the screen is unfinished.** At first it had a Refresh button, but trying it showed that a finished job then looks stuck.

## Blocking private and local addresses

- **Choice:** the worker refuses to connect to private and local network addresses, unless `ALLOW_PRIVATE_ADDRESSES` is on.
- **Why:** entering `http://rabbitmq:15672` made the crawler visit our own RabbitMQ. On a public server, anyone could explore the internal network that way (SSRF).
- **Alternative:** checking the URL when a job is created. That misses public names that lead to a private address, and names that change after the check.
- **Trade-offs:** crawling a site on your own computer needs the setting. A site with both public and private addresses is refused. The list of ranges is our own, because .NET doesn't have one. If the worker is set up to use a web proxy, the check sees the proxy's address and not the website's.
- **The message says that the address is private.** This reveals whether an internal name exists, though not what is there. It is clearer for someone who enters `localhost` by accident. On a public server we would show "Could not connect" and put the real reason only in the logs.

## Downloading ahead

- **Choice:** up to 5 pages are downloaded at the same time, but they are handled and saved one by one, in the same order as before.
- **Why:** most of a crawl is spent waiting for the website. The fixed order keeps the tree, the page limit and resuming the same.
- **Measured, 200 pages each:** a fast site went from 10.6 to 3.3 seconds, with the same pages, order, parents and ratios. A slow news site took 66 to 101 seconds in four crawls before, and 3 to 83 in four crawls after. Its own speed changes a lot between runs, so part of that difference may not come from this change.
- **Alternative:** handling pages fully in parallel. The order would then differ from run to run.
- **Trade-offs:** the website gets up to 5 requests at once instead of 1. We would add a limit per website if site owners complained or blocked us.

## Canceling a job

- **Choice:** the API marks the job Canceled, and the worker checks for that before each page. Pages that were already saved stay visible.
- **Alternative:** sending a cancel message to the worker. It would stop a little sooner, but the message could get lost or reach the wrong worker.
- **Trade-offs:** one small query per page. A page that is already being downloaded is finished first, which can take up to about 33 seconds if the site doesn't answer.
