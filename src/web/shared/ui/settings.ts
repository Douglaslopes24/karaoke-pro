import { useEffect, useState } from 'preact/hooks';
import { api } from '../api';
import { run } from './controls';

export type Save<T> = (change: Partial<T>) => Promise<unknown>;

/** Uma seção das configurações: a mudança aparece na hora, e volta atrás se o servidor não aceitar. */
export function useSettings<T extends object>(section: string): readonly [T | null, Save<T>] {
  const [settings, setSettings] = useState<T | null>(null);
  const load = () => run(async () => setSettings(await api.get<T>(`/api/settings/${section}`)));
  useEffect(() => void load(), [section]);
  const save = async (change: Partial<T>) => {
    setSettings((now) => now && { ...now, ...change });
    if (!(await run(async () => setSettings(await api.patch<T>(`/api/settings/${section}`, change))))) {
      await load();
    }
  };
  return [settings, save];
}
