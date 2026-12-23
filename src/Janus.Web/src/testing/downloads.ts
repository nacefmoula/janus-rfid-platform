export interface Download {
  readonly name: string;
  readonly text: string;
}

/** Garde les fichiers qu'un écran enregistre, au lieu de les télécharger. */
export function catchDownloads(): () => Promise<Download[]> {
  const contents: Blob[] = [];
  const names: string[] = [];
  spyOn(URL, 'createObjectURL').and.callFake(content => {
    contents.push(content as Blob);
    return 'blob:test';
  });
  const click = HTMLAnchorElement.prototype.click;
  spyOn(HTMLAnchorElement.prototype, 'click').and.callFake(function (this: HTMLAnchorElement) {
    if (this.download) names.push(this.download);
    else click.call(this);
  });
  return () => Promise.all(contents.map(async (content, index) => ({ name: names[index], text: await content.text() })));
}
