import '@/styles/base.css';
import '@/styles/desk.css';
import './controle.css';
import './score.css';
import './ranking.css';
import { render } from 'preact';
import { openSession } from '@/session';
import { App } from './App';
import { preferLocalName } from './handoff';
import { prepareOffline } from './parts/Install';

void openSession();
void prepareOffline();
preferLocalName();
render(<App />, document.getElementById('app')!);
