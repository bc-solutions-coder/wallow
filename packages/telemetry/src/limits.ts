export const LIMITS = {
  valueBytes: 1024,
  attributes: 32,
  identityLength: 128,
  stackFrames: 16,
  links: 8,
  events: 16,
  metricCardinality: 256,
  headerBytes: 16_384,
  acknowledgementBytes: 65_536,
  requestBytes: 1_048_576,
  bufferedBytes: 8_388_608,
  recordsPerBatch: 256,
  maxRecords: 1024,
  pointsPerBatch: 64,
  exportMs: 5000,
  jitterMs: 500,
  ageMs: 30_000,
  attempts: 3,
};
export const NANOSECONDS_PER_MILLISECOND = 1_000_000n;
// OTel HTTP histogram boundaries in seconds, plus the two-second service objective.
export const HTTP_BUCKETS = [
  // eslint-disable-next-line no-magic-numbers
  0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2, 2.5, 5, 7.5, 10,
];
