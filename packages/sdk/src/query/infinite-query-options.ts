import {
  infiniteQueryOptions as tanstackInfiniteQueryOptions,
  type InfiniteData,
  type QueryKey,
  type QueryKeyWithDataTag,
  type UndefinedInitialDataInfiniteOptions,
} from "@tanstack/react-query";

// Hey API supplies five explicit type arguments and omits initialData. Select
// that overload so declaration emit doesn't capture TanStack's unset marker.
// The runtime function and the cache key's page and error types stay intact.
export const infiniteQueryOptions: <TPage, TError, TData, TKey extends QueryKey, TParam>(
  options: UndefinedInitialDataInfiniteOptions<TPage, TError, TData, TKey, TParam>,
) => UndefinedInitialDataInfiniteOptions<TPage, TError, TData, TKey, TParam> &
  QueryKeyWithDataTag<TKey, InfiniteData<TPage, TParam>, TError> = tanstackInfiniteQueryOptions;
