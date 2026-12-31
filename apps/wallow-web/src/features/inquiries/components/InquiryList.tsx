import { isApiFailure } from "@bc-solutions-coder/api-errors";
import { useInfiniteQuery, useQueryClient } from "@bc-solutions-coder/query";
import type { InquirySummary } from "@bc-solutions-coder/sdk";
import {
  Badge,
  Button,
  EmptyState,
  FailureBanner,
  ListCard,
  ListRow,
  MutedText,
  Text,
} from "@bc-solutions-coder/ui";
import { Link, useRouteContext, useRouter } from "@tanstack/react-router";

import { useEffect } from "react";

import { inquiryPages, queriesWithTag, type InquiryScope } from "../api";

/**
 * The row's stacked identity block — name over an optional company line. Its own
 * component because `li > div > span` would otherwise exceed the repo's JSX
 * nesting budget.
 */
function InquiryIdentity({ inquiry }: { inquiry: InquirySummary }) {
  return (
    <div className="flex flex-col">
      <Text
        as="span"
        variant="bodySm"
        color="onCard"
        weight="medium"
        data-testid="inquiry-item-name"
      >
        {inquiry.name}
      </Text>
      {inquiry.company === null ? null : (
        <Text as="span" variant="caption" color="muted" data-testid="inquiry-item-company">
          {inquiry.company}
        </Text>
      )}
    </div>
  );
}

/**
 * A single inquiry row (extracted to keep the list's JSX nesting shallow).
 *
 * As in `OrganizationList`, `ListRow`'s `render` substitutes the `li`, so the
 * row itself is the `Link` to the inquiry's detail route.
 */
function InquiryRow({ inquiry }: { inquiry: InquirySummary }) {
  return (
    <ListRow
      name="inquiry"
      render={<Link to="/dashboard/inquiries/$inquiryId" params={{ inquiryId: inquiry.id }} />}
    >
      <InquiryIdentity inquiry={inquiry} />
      <Badge data-testid="inquiry-item-status">{inquiry.status}</Badge>
    </ListRow>
  );
}

/**
 * The no-inquiries card. It keeps the list's original sentence, "No inquiries
 * yet.", as the card heading rather than rewriting it — a restyle adds chrome,
 * it never drops a text node.
 */
function InquiriesEmptyState() {
  return (
    <EmptyState
      data-testid="inquiries-empty-state"
      icon="🐷"
      message="No inquiries yet."
      description="Nothing has arrived here. New inquiries show up as soon as one is submitted."
    />
  );
}

const BAD_REQUEST = 400;
const UNAUTHORIZED = 401;
const FORBIDDEN = 403;

function useInquiryEvents(scope: InquiryScope) {
  const client = useQueryClient();
  useEffect(() => {
    if (!scope.userId || !scope.tenantId || typeof EventSource === "undefined") {
      return;
    }
    const stream = new EventSource("/api/events?subscribe=Inquiries");
    const refresh = () => {
      void client.invalidateQueries(queriesWithTag("Inquiries"));
    };
    // The connection is filtered server-side. Always refetch authorized data,
    // including after a disconnect, instead of merging untrusted event payloads.
    stream.addEventListener("message", refresh);
    stream.addEventListener("error", () => {
      stream.addEventListener("open", refresh, { once: true });
    });
    return () => stream.close();
  }, [client, scope.tenantId, scope.userId]);
}

export function InquiryList({ scope }: { scope: InquiryScope }) {
  const { sdk } = useRouteContext({ from: "__root__" });
  const cache = useQueryClient();
  const router = useRouter();
  const options = inquiryPages(sdk.client, scope);
  const query = useInfiniteQuery(options);
  useInquiryEvents(scope);

  if (query.isPending) {
    return (
      <MutedText data-testid="inquiries-loading" className="text-center py-12">
        Loading inquiries…
      </MutedText>
    );
  }

  const status = isApiFailure(query.error) ? query.error.status : undefined;
  const denied = status === UNAUTHORIZED || status === FORBIDDEN;
  const restart = status === BAD_REQUEST && query.isFetchNextPageError;
  const retry = () => {
    if (denied) {
      // The session may have changed in another tab. Let the loader resolve
      // the current reader before requesting any more rows.
      cache.removeQueries({ queryKey: options.queryKey, exact: true });
      void router.invalidate();
    } else if (restart) {
      void cache.resetQueries({ queryKey: options.queryKey, exact: true });
    } else if (query.isFetchNextPageError) {
      void query.fetchNextPage();
    } else {
      void query.refetch();
    }
  };
  if (!query.data || denied) {
    return <FailureBanner data-testid="inquiries-error" error={query.error} onRetry={retry} />;
  }

  const inquiries = query.data.pages.flatMap((page) => page.items);
  return (
    <div className="space-y-4">
      {inquiries.length === 0 ? (
        <InquiriesEmptyState />
      ) : (
        <ListCard name="inquiries">
          {inquiries.map((inquiry) => (
            <InquiryRow key={inquiry.id} inquiry={inquiry} />
          ))}
        </ListCard>
      )}
      {query.isError && (
        <FailureBanner data-testid="inquiries-error" error={query.error} onRetry={retry} />
      )}
      {query.hasNextPage && !restart && (
        <Button
          type="button"
          data-testid="inquiries-more"
          disabled={query.isFetching}
          onClick={() => void query.fetchNextPage()}
        >
          {query.isFetchingNextPage ? "Loading more…" : "Load more"}
        </Button>
      )}
      {!query.hasNextPage && inquiries.length > 0 && (
        <MutedText role="status">All inquiries loaded.</MutedText>
      )}
    </div>
  );
}
