import { expect, plug, test } from './karaoke.ts';

// A sala do ensaio tem microfones para ligar e uma caixa que eles ouvem.
test.use({ isRehearsal: true });

test('na primeira vez o painel abre pelo assistente e, no fim, a casa está montada', async ({ devices, karaoke }) => {
  await plug(karaoke);
  const panel = await devices.panel({ isFirstTime: true });
  const question = panel.getByRole('heading', { level: 1 });
  const [next, later] = [panel.getByRole('button', { name: 'Continuar' }), panel.getByRole('button', { name: 'Deixar para depois' })];

  await expect(question).toHaveText('De onde vêm as músicas?');
  await expect(panel.getByText(/^\d+ músicas$/)).toBeVisible();
  await next.click();

  await expect(question).toHaveText('Por onde a música sai?');
  await expect(panel.getByText('Nada saindo agora')).toBeVisible();
  await panel.getByRole('button', { name: 'Tocar um som de teste' }).click();
  await expect(panel.getByText('Limpo, sem distorção')).toBeVisible();
  await next.click();

  await expect(question).toHaveText('Onde as pessoas cantam?');
  await expect(later).toBeVisible();
  await panel.getByRole('button', { name: 'Usar Microfone USB simulado' }).click();
  await expect(panel.getByRole('meter', { name: 'Nível de Microfone 1' })).toBeVisible();
  await next.click();

  await expect(question).toHaveText('Quanto o som demora?');
  await expect(later).toBeVisible();
  await panel.getByRole('button', { name: 'Medir' }).click();
  await expect(panel.getByText(/^Atraso de \d+ ms$/)).toBeVisible();
  await next.click();

  await expect(question).toHaveText('Para onde o público olha?');
  await expect(later).toBeVisible();
  const tv = await devices.tv();
  await panel.getByRole('button', { name: 'Testar imagem e som' }).click();
  await expect(tv.getByRole('heading', { name: 'A bola bate junto com o estalo?' })).toBeVisible();
  // Quem sai do passo não deixa a sala estalando.
  await next.click();
  await expect(tv.locator('.idle')).toBeVisible();

  await expect(question).toHaveText('Quem comanda a festa?');
  await expect(later).toBeVisible();
  await devices.tablet();
  await next.click();

  await expect(question).toHaveText('Pode abrir a casa');
  await expect(panel.getByText('pronto', { exact: true })).toHaveCount(6);
  await panel.getByRole('button', { name: 'Terminar' }).click();
  await expect(question).toHaveText('Conexão');
  await panel.reload();
  await expect(question).toHaveText('Conexão');
});

test('quem tem pressa sai do assistente e, na volta, vê o que ficou para depois', async ({ devices, karaoke }) => {
  await plug(karaoke);
  const panel = await devices.panel({ isFirstTime: true });
  const question = panel.getByRole('heading', { level: 1 });
  await panel.getByRole('button', { name: 'Sair do assistente' }).click();
  await expect(question).toHaveText('Conexão');

  await panel.getByRole('link', { name: 'Sistema' }).click();
  await panel.getByRole('button', { name: 'Abrir o assistente' }).click();
  await panel.getByRole('button', { name: 'Tablet' }).click();
  await expect(panel.getByRole('button', { name: 'Microfones depois' })).toBeVisible();
  await expect(panel.getByRole('button', { name: 'Músicas pronto' })).toBeVisible();
  await panel.getByRole('button', { name: /^(Continuar|Deixar para depois)$/ }).click();
  await expect(panel.getByText(/^Dá para começar assim mesmo\. Ficou para depois: microfones, atraso/)).toBeVisible();
  await panel.getByRole('listitem').filter({ hasText: 'Microfones' }).getByRole('button', { name: 'Fazer agora' }).click();
  await expect(question).toHaveText('Onde as pessoas cantam?');
});
