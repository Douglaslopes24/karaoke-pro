const plural = new Intl.PluralRules('pt-BR');

/** 754000 → "12:34". */
export function clock(ms: number): string {
  const total = Math.max(0, Math.floor(ms / 1000));
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = String(total % 60).padStart(2, '0');
  return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${seconds}` : `${minutes}:${seconds}`;
}

/** count(1, 'música', 'músicas') → "1 música". */
export function count(value: number, one: string, many: string): string {
  return `${value.toLocaleString('pt-BR')} ${plural.select(value) === 'one' ? one : many}`;
}

/** Nota com uma casa: 87.25 → "87,3". */
export function points(value: number): string {
  return value.toLocaleString('pt-BR', { minimumFractionDigits: 1, maximumFractionDigits: 1 });
}

/** 1288490189 → "1,2 GB". */
export function bytes(value: number): string {
  const units = ['bytes', 'KB', 'MB', 'GB', 'TB'];
  let unit = 0;
  while (value >= 1000 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }

  return `${value.toLocaleString('pt-BR', { maximumFractionDigits: value < 10 && unit > 0 ? 1 : 0 })} ${units[unit]}`;
}

/** "agora", "há 5 min", "ontem às 21:40", "12 de mar." */
export function ago(iso: string, now = new Date()): string {
  const date = new Date(iso);
  const seconds = (now.getTime() - date.getTime()) / 1000;
  if (seconds < 60) {
    return 'agora';
  }

  if (seconds < 3600) {
    return `há ${Math.floor(seconds / 60)} min`;
  }

  const time = date.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
  const days = Math.round((startOfDay(now) - startOfDay(date)) / 86400000);
  if (days === 0) {
    return `hoje às ${time}`;
  }

  if (days === 1) {
    return `ontem às ${time}`;
  }

  return date.toLocaleDateString('pt-BR', { day: 'numeric', month: 'short', year: date.getFullYear() === now.getFullYear() ? undefined : 'numeric' });
}

/** "Maria", "Maria e João", "Maria, João e Bia". */
export function names(list: readonly string[]): string {
  return list.length < 2 ? (list[0] ?? '') : `${list.slice(0, -1).join(', ')} e ${list[list.length - 1]}`;
}

function startOfDay(date: Date): number {
  return new Date(date.getFullYear(), date.getMonth(), date.getDate()).getTime();
}
