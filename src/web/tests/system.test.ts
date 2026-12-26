import { describe, expect, it } from 'vitest';
import { dataText } from '../painel/parts/DataNotice';

const now = new Date('2026-12-26T22:00:00');
const at = (text: string) => new Date(text).toISOString();
const healthy = { copiedAt: at('2026-12-26T19:30:00'), isDamaged: false, restoration: null };

describe('aviso sobre os dados', () => {
  it('não aparece enquanto está tudo certo', () => {
    expect(dataText(healthy, now)).toBeNull();
    expect(dataText({ ...healthy, copiedAt: null }, now)).toBeNull();
  });

  it('diz de quando é a cópia que entrou no lugar e o que se perdeu', () => {
    const text = dataText({ ...healthy, restoration: { copiedAt: at('2026-12-25T21:40:00'), damagedFile: 'C:\\dados\\copias\\x.db' } }, now)!;
    expect(text.title).toBe('O arquivo de dados estava danificado.');
    expect(text.detail).toContain('voltou à cópia feita ontem às 21:40: o que foi cantado e cadastrado depois dela se perdeu.');
    expect(text.detail).toContain('guardado em C:\\dados\\copias\\x.db.');
  });

  it('sem nenhuma cópia, avisa que recomeçou do zero', () => {
    expect(dataText({ ...healthy, restoration: { copiedAt: null, damagedFile: 'x.db' } }, now)!.detail).toContain('recomeçou sem participantes, histórico e ajustes');
  });

  it('danificado com o programa aberto, explica como consertar', () => {
    expect(dataText({ ...healthy, isDamaged: true }, now)!.detail).toBe('Encerre e abra o Karaokê Pro: ele volta sozinho à última cópia boa, feita hoje às 19:30.');
    expect(dataText({ ...healthy, copiedAt: null, isDamaged: true }, now)!.detail).toContain('recomeça sem o histórico');
  });
});
