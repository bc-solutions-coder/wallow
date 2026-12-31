import { isApiFailure } from "@bc-solutions-coder/api-errors";
import { infiniteQueryOptions } from "@bc-solutions-coder/query";
import {
  inquiriesGetSummaries,
  inquiriesGetSubmittedSummaries,
  type WallowSdk,
} from "@bc-solutions-coder/sdk";
import {
  inquiriesGetSummariesQueryKey,
  inquiriesGetSubmittedSummariesQueryKey,
} from "@bc-solutions-coder/sdk/query";

export {
  inquiriesAddCommentMutation,
  inquiriesGetAllOptions,
  inquiriesGetAllQueryKey,
  inquiriesGetByIdOptions,
  inquiriesGetByIdQueryKey,
  inquiriesGetCommentsOptions,
  inquiriesGetCommentsQueryKey,
  inquiriesSubmitMutation,
  inquiriesUpdateStatusMutation,
  queriesForOperation,
  queriesWithTag,
} from "@bc-solutions-coder/sdk/query";

const UNAUTHORIZED = 401;
interface SessionIdentity {
  sub: string;
  organizationId?: string;
}

export interface InquiryScope {
  readonly tenantId: string | null;
  readonly userId: string;
}

// The API profile omits the active organization. The existing BFF user endpoint
// shares the request's SDK transport (including SSR cookies and internal origin).
// Return only cache identifiers. Never dehydrate the session or its CSRF token.
export async function readInquiryScope(client: WallowSdk["client"]): Promise<InquiryScope | null> {
  const origin = new URL(client.buildUrl({ url: "/" })).origin;
  try {
    const user = await client.get<SessionIdentity, unknown, true, "data">({
      baseUrl: origin,
      url: "/bff/user",
      throwOnError: true,
      responseStyle: "data",
      cache: "no-store",
    });
    return { tenantId: user.organizationId ?? null, userId: user.sub };
  } catch (error) {
    if (isApiFailure(error) && error.status === UNAUTHORIZED) {
      return null;
    }
    throw error;
  }
}

export function inquiryPages(
  client: WallowSdk["client"],
  scope: InquiryScope,
  audience: "tenant" | "submitted" = "tenant",
  status?: string,
) {
  const submitted = audience === "submitted";
  const key = submitted ? inquiriesGetSubmittedSummariesQueryKey : inquiriesGetSummariesQueryKey;
  const read = submitted ? inquiriesGetSubmittedSummaries : inquiriesGetSummaries;
  const filter = status?.trim().toLowerCase();
  const query = { limit: 25, ...(filter ? { status: filter } : {}) };
  return infiniteQueryOptions({
    // Generated metadata stays first so SDK operation and tag predicates keep working.
    queryKey: [
      ...key({ client, query }),
      { audience, tenantId: scope.tenantId, userId: scope.userId },
    ] as const,
    initialPageParam: null as string | null,
    queryFn: ({ pageParam, signal }) =>
      read({
        client,
        signal,
        headers: {
          "x-wallow-expected-subject": scope.userId,
          "x-wallow-expected-organization": scope.tenantId ?? "",
        },
        query: { ...query, ...(pageParam ? { cursor: pageParam } : {}) },
        throwOnError: true,
      }),
    getNextPageParam: (page) => page.nextCursor ?? undefined,
    staleTime: 30_000,
  });
}
