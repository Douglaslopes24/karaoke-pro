import { signal } from '@preact/signals';

export const path = signal(location.pathname);

export function navigate(to: string, replace = false): void {
  if (to === location.pathname) {
    return;
  }

  history[replace ? 'replaceState' : 'pushState'](null, '', to);
  path.value = location.pathname;
  scrollTo(0, 0);
}

addEventListener('popstate', () => {
  path.value = location.pathname;
});

/** Casa "/artistas/:id" com o endereço atual e devolve os parâmetros, ou nulo. */
export function match(pattern: string, current = path.value): Record<string, string> | null {
  const expected = pattern.split('/').filter(Boolean);
  const actual = current.split('/').filter(Boolean);
  if (expected.length !== actual.length) {
    return null;
  }

  const params: Record<string, string> = {};
  for (let i = 0; i < expected.length; i++) {
    const part = expected[i]!;
    if (part.startsWith(':')) {
      params[part.slice(1)] = decodeURIComponent(actual[i]!);
    } else if (part !== actual[i]) {
      return null;
    }
  }

  return params;
}
