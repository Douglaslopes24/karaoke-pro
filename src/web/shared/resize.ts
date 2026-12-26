/**
 * Avisa quando o elemento muda de tamanho, e uma vez logo de início. Para o navegador, sair da página
 * também é mudar de tamanho, e esse aviso chega antes de o componente ser limpo: o elemento já não tem
 * medida nem estilo, e desenhar nele só daria erro.
 */
export function onResize(element: Element, react: () => void): () => void {
  const observer = new ResizeObserver(() => {
    if (element.isConnected) {
      react();
    }
  });
  observer.observe(element);
  return () => observer.disconnect();
}
