# 09 — Implement optimization, cleanup and storage migration

## Objective

Preserve the logical file ID during processing and operational moves, including interruption or retry.

## Scope and affected areas

Optional media integration, worker scheduling, object cleanup, storage migrations and diagnostics.

## Implementation steps

1. Port the generic catalog for 18 extensions covering image, video, audio and PDF. Keep purpose profiles configurable and permit host-defined document types such as spreadsheets. Optimize eligible images/video with ImageMagick, FFmpeg and ffprobe. Expose scheduling, time zone, process timeout, concurrency, disk and decode limits.
2. Verify format, dimensions, animation/alpha, relevant color/profile and stream properties and minimum savings. Store and verify the candidate first, atomically switch the active version and enqueue delayed cleanup. Skip or fail safely while preserving the original.
3. Reconcile abandoned sessions, expired leases and orphaned objects using bounded batches, pagination and cancellation. Recheck references and version immediately before physical deletion. Invalidate cached URLs on replacement/deletion.
4. Support bucket and provider migration with configurable routing for temporary, permanent, raw and quarantine areas. Add a dry run, checkpoint, per-object result, verification of bytes and metadata, repeatable cutover and optional source removal after verified cutover. Preserve access and retention state.
5. Expose health, structured logs, traces and metrics for work lag, retry, outstanding cleanup, upload/download bytes and optimizer savings. Keep diagnostics injectable and redact sensitive values.

## Acceptance criteria

- [ ] A killed worker can resume safely at each write/switch/delete boundary without losing the last readable version.
- [ ] Equal-length, different-content objects fail storage migration verification. An interrupted migration and its replay preserve references.
- [ ] Compression skips oversized or low-savings candidates and preserves the original on failure. Record memory, disk use and throughput against named fixtures.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 05, 06 and 08. Exercise jobs on supported stores with observation disabled as well as enabled.

## Deviations

The supplied optimizer handles static PNG and lossless MP4 remux. Other catalog formats can be uploaded without being optimized. The host schedules bounded pages. Inventory removes expired staging and tombstoned-file objects, and reports ambiguous live-file objects for review. See [measurements and operational behavior](../operations.md).