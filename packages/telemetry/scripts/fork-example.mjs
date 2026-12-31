// Start this module after the host has installed its providers. No provider belongs to the feature.
import { metrics, trace } from "@opentelemetry/api";

const scope = "orchard.inquiries";
const ONE_ATTEMPT = 1;
const tracer = trace.getTracer(scope);
const submissions = metrics.getMeter(scope).createCounter("inquiry.submissions", {
  description: "Completed inquiry submission attempts",
});

/** @param {{info(event: string, fields: {outcome: string}): void}} logger
 * @param {boolean} accepted
 */
export function submitInquiry(logger, accepted) {
  return tracer.startActiveSpan("inquiry.submit", (span) => {
    try {
      const outcome = accepted ? "accepted" : "rejected";
      span.setAttribute("outcome", outcome);
      logger.info(accepted ? "inquiry.submitted" : "inquiry.rejected", { outcome });
      submissions.add(ONE_ATTEMPT, { outcome });
    } finally {
      span.end();
    }
  });
}
