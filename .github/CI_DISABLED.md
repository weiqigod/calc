# GitHub Actions temporarily manual

Automatic GitHub Actions runs are paused while the account-level billing and
spending-limit issue is unresolved. The workflow remains available through
manual `workflow_dispatch`, but it does not run on pushes or pull requests.

## Required local gate

Before opening or merging a pull request, run:

```bash
./scripts/ci-local.sh
```

This is the authoritative gate. It validates task files, reconciles the backlog
with Git history, checks the generated golden corpus, builds with warnings as
errors, runs the complete test suite, enforces the coverage floor, verifies
formatting, and exercises the real binary through the smoke suite.

The manual GitHub workflow calls this same script rather than restating its
steps, so a manual Actions result and a local result cannot silently drift apart.

Changes to the parser acceptance boundary or NativeAOT performance contract may
also require the dedicated acceptance commands documented by the relevant task
or specification section:

```bash
./scripts/parser-fuzz.sh 1000000 12648430
./scripts/spec-performance.sh
```

## Re-enabling automatic Actions

Once GitHub Actions billing is working again:

1. Restore `pull_request` and `push` triggers in `.github/workflows/ci.yml`.
2. Run the workflow manually and confirm that `scripts/ci-local.sh` passes on the
   hosted runner.
3. Configure branch protection to require that hosted check before merging.
4. Update this document and the README to remove the temporary billing note.
