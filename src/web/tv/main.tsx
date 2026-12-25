import '@/styles/base.css';
import './tv.css';
import { render } from 'preact';
import { openSession } from '@/session';
import { startMelodies } from './notes/melody';
import { startSheets } from './sheet';
import { Tv } from './Tv';

void openSession();
startSheets();
startMelodies();
render(<Tv />, document.getElementById('app')!);
