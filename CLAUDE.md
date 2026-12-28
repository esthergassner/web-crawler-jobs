# Technical assessment

A timed software exercise: the submission must be received within 4.5 hours of the assessment being sent. Count from the time on their email, and aim to submit 15 minutes early. The assignment PDF is the source of truth. If anything here conflicts with it, the PDF wins.

AI-assisted development is encouraged by the company's preparation guide. Follow any further rules in the PDF.

## Before writing code

1. Read the whole PDF.
2. List every requirement in `docs/REQUIREMENTS.md`, including submission rules and anything optional.
3. Point out anything ambiguous. Ask me if the answer changes the design; otherwise pick a sensible reading and log it in `docs/DECISIONS.md`.
4. Propose a short plan and wait for my OK.

## While building

- Get the simplest version working end to end first, then add to it.
- Finish the required items before any optional ones. Don't add features the PDF doesn't ask for.
- Prefer simple, well-known approaches that I can explain in an interview.
- Design and write this from the requirements in the PDF. Don't look up or copy other people's solutions to this assignment.
- Write tests for the core logic as you go.
- Commit small, working steps with clear messages.
- Never commit passwords, keys or `.env` files. Provide a `.env.example` if settings are needed.
- Log significant choices in `docs/DECISIONS.md` when they are made.
- If something is stuck for about 15 minutes, stop and suggest a simpler route.

## Technical defaults

- Target the .NET version the PDF names. If it doesn't name one, use .NET 10.
- Keep the `dotnet-ef` and EF Core package versions compatible with that .NET version.
- Keep connection strings in settings, never in code. Explain in the README how to change them.
- Nothing may depend on this PC: no local paths, machine names or certificates.
- If something couldn't be tested here, such as a Docker file, say so in the README.

## Before calling something done

- Run it and run the tests. Report failures plainly.
- Tick a requirement only after seeing it work.

## Before submitting

- Follow the README from a clean copy of the project and confirm it runs.
- Check every line of `docs/REQUIREMENTS.md`.
- List anything unfinished under Known gaps in the README.
- Walk me through the code so I can explain it.
- Submit a GitHub repository or a ZIP of the project folder, plus anything else the PDF asks for.
- GitHub: push everything and confirm the reviewers can open the repo. If it's private, they need to be invited.
- ZIP: create it with `git archive` so it contains only committed files, then extract it and check that it runs.
