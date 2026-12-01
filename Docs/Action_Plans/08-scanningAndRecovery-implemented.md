# 08 — Implement scanning and outage recovery

## Objective

Make availability and scan verdict independent and automatically revisit every file released during a scanner outage.

## Scope and affected areas

ClamAV integration, persistent scan jobs, authorization checks, metadata and optional lifecycle events.

## Implementation steps

1. Distinguish disabled scanning, scanner unavailable, pending, clean and infected outcomes from format/hash validation failures. Release only otherwise valid content according to host access rules.
2. When an enabled scanner is unavailable, commit Available plus Unscanned and the reason with a durable rescan job. Expose the verdict through public metadata and optional events. Recover jobs automatically without a host subscriber.
3. Bind scans to immutable bytes and the relevant policy. Claim work with renewable leases, bound retries and track backlog age. A late scan may only update the scanned representation. Retain lineage across replacements and generated derivatives.
4. Quarantine infected content, deny new reads and link issuance across affected references, invalidate caches and record the transition. Document direct links already issued per provider and test access after quarantine and expiry.

## Acceptance criteria

- [ ] During an outage an authorized download succeeds, metadata shows Unscanned and no clean event is raised.
- [ ] After restart the SDK obtains a real verdict automatically. Clean preserves availability; infected blocks new reads of affected bytes.
- [ ] Two workers, deduplication, deletion during scanning and a late verdict for a replaced file cannot clear or contaminate the wrong version.
- [ ] Build the affected projects without warnings and run the relevant tests locally against [the specification](../source.md).

## Dependencies and risks

Depends on 05 and 06. Verify optional notifications through 07 with observation both enabled and disabled.

## Deviations

During an outage, authorized streaming stays available and signed download issuance waits for a definitive verdict. Shared content keeps its verdict and recovery lease on its physical anchor. The SDK gate takes effect immediately on subsequent reads; an existing provider bearer URL follows its provider's expiry or revocation policy. See [the scanning guide](../scanning.md).