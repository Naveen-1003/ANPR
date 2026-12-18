import { DestroyRef, WritableSignal, effect, inject, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';

/**
 * Keeps a signal in sync with a URL query parameter (e.g. `/settings?tab=users`), so that
 * a page refresh, a bookmark or the browser Back button restores the same tab/view.
 * - The default value is left out of the URL to keep it clean.
 * - Writes use `replaceUrl`, so switching tabs does not pile up Back-button history.
 * Call once from a component constructor (needs an injection context).
 */
export function syncQueryParam<T extends string>(
  state: WritableSignal<T>,
  key: string,
  allowed: readonly T[],
  defaultValue: T,
  /** optional friendlier URL names, e.g. { 'Last 7 days': '7d' } */
  urlNames?: Partial<Record<T, string>>,
): void {
  const route = inject(ActivatedRoute);
  const router = inject(Router);
  const destroyRef = inject(DestroyRef);
  const toUrl = (v: T): string => urlNames?.[v] ?? v;
  const parse = (raw: string | null): T => allowed.find((a) => raw !== null && toUrl(a) === raw) ?? defaultValue;

  // restore from the URL straight away (before the first render)
  state.set(parse(route.snapshot.queryParamMap.get(key)));

  // URL -> state (Back/Forward, sidebar link to the bare page)
  route.queryParamMap.pipe(takeUntilDestroyed(destroyRef)).subscribe((p) => {
    const v = parse(p.get(key));
    if (v !== state()) state.set(v);
  });

  // state -> URL
  effect(() => {
    const v = state();
    untracked(() => {
      const current = route.snapshot.queryParamMap.get(key);
      const wanted = v === defaultValue ? null : toUrl(v);
      if ((current ?? null) === wanted) return;
      void router.navigate([], { relativeTo: route, queryParams: { [key]: wanted }, queryParamsHandling: 'merge', replaceUrl: true });
    });
  });
}
