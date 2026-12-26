import { useEffect, useState } from 'preact/hooks';
import { DatabaseBackup, ListChecks } from 'lucide-preact';
import { api } from '@/api';
import { ago } from '@/format';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { run, Switch, toast } from '@/ui/controls';
import { Module, Page } from '../layout';

interface SystemInfo {
  version: string;
  startedAt: string;
  memoryMb: number;
  dataDirectory: string;
  databaseMb: number;
  system: string;
  processors: number;
}

interface LogEntry {
  at: string;
  level: string;
  source: string;
  message: string;
}

export function SystemPage() {
  const [info, setInfo] = useState<SystemInfo | null>(null);
  const [log, setLog] = useState<LogEntry[] | null>(null);
  const shell = realtime.topic('shell').value;

  useEffect(() => {
    const load = async () => {
      setInfo(await api.get('/api/system'));
      setLog(await api.get('/api/system/log'));
    };
    void run(load);
    const timer = setInterval(() => void load().catch(() => {}), 5000);
    return () => clearInterval(timer);
  }, []);

  const backup = () =>
    run(async () => {
      const { path } = await api.post<{ path: string }>('/api/system/backup');
      toast(`Cópia salva em ${path}`);
    });

  return (
    <Page title="Sistema" intro="Situação do servidor, cópia de segurança e registro de problemas.">
      <div class="columns">
        <Module label="Servidor">
          {info && (
            <dl class="facts">
              <dt>Versão</dt>
              <dd>{info.version}</dd>
              <dt>No ar desde</dt>
              <dd>{ago(info.startedAt)}</dd>
              <dt>Memória em uso</dt>
              <dd>{info.memoryMb} MB</dd>
              <dt>Sistema</dt>
              <dd>{info.system}</dd>
            </dl>
          )}
        </Module>
        <Module label="Dados">
          {info && (
            <dl class="facts">
              <dt>Pasta</dt>
              <dd class="path">{info.dataDirectory}</dd>
              <dt>Banco</dt>
              <dd>{info.databaseMb.toLocaleString('pt-BR')} MB</dd>
            </dl>
          )}
          <button type="button" class="button small" onClick={backup}>
            <DatabaseBackup size={16} /> Fazer cópia agora
          </button>
        </Module>
        <Module label="Assistente inicial" class="span">
          <p>Músicas, som, microfones, televisão e tablet, um passo de cada vez. Útil quando a sala ou os aparelhos mudam.</p>
          <button type="button" class="button small" onClick={() => navigate('/painel/comecar')}>
            <ListChecks size={16} /> Abrir o assistente
          </button>
        </Module>
        {shell?.available && (
          <Module label="Windows" class="span">
            <Switch
              label="Iniciar junto com o Windows"
              hint="O servidor abre em segundo plano e os tablets já encontram o karaokê no ar."
              checked={shell.startWithWindows}
              onChange={(enabled) => void run(() => api.post('/api/shell/startup', { enabled }))}
            />
          </Module>
        )}
        <Module label="Avisos e erros recentes" class="span">
          {log?.length === 0 && <p class="hint">Nenhum problema registrado desde que o servidor abriu.</p>}
          <ul class="log">
            {log?.map((entry, i) => (
              <li key={`${entry.at}-${i}`}>
                <time class="numbers">{new Date(entry.at).toLocaleTimeString('pt-BR')}</time>
                <span class={entry.level === 'AVISO' ? 'tag warn' : 'tag bad'}>{entry.level.toLowerCase()}</span>
                <span>{entry.message.split('\n')[0]}</span>
              </li>
            ))}
          </ul>
        </Module>
      </div>
    </Page>
  );
}
