import '@/styles/base.css';
import '@/styles/desk.css';
import './painel.css';
import { render } from 'preact';
import { openSession } from '@/session';
import { App } from './App';

void openSession();
render(<App />, document.getElementById('app')!);
