import { useEffect, useRef } from "react";
import type { RefObject } from "react";

/** How far below the viewport the next page starts loading, so it is usually there before the reader arrives. */
const preloadMargin = "320px";

/**
 * Infinite scroll: calls `onLoadMore` when the element of the returned ref (a marker after the list) comes within
 * `preloadMargin` of the viewport, while `enabled`. It only adds to the "Load more" button, which stays for keyboard
 * and screen reader users and wherever `IntersectionObserver` is missing (jsdom): scrolling never is the only way.
 */
export function useInfiniteScroll<Element extends HTMLElement>(
  enabled: boolean,
  onLoadMore: () => void,
): RefObject<Element | null> {
  const marker = useRef<Element>(null);
  const loadMore = useRef(onLoadMore);

  useEffect(() => {
    loadMore.current = onLoadMore;
  }, [onLoadMore]);

  useEffect(() => {
    const element = marker.current;
    if (!enabled || element === null || !("IntersectionObserver" in window)) {
      return undefined;
    }
    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          loadMore.current();
        }
      },
      { rootMargin: `0px 0px ${preloadMargin} 0px` },
    );
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, [enabled]);

  return marker;
}
