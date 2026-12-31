/** Un son par réponse, pour qui ne voit pas le feu : une note qui monte pour le vert, deux notes graves pour le rouge. */
const NOTES = { green: [[880, 0, 0.12], [1320, 0.12, 0.2]], red: [[220, 0, 0.22], [220, 0.3, 0.3]] } as const;

export class LightSound {
  private audio: AudioContext | null = null;

  /** À appeler pendant le clic : un navigateur refuse un son que personne n'a demandé. */
  prepare(): void {
    try {
      this.audio ??= new AudioContext();
    } catch {
      this.audio = null; // sans sortie audio, le feu suffit
    }
  }

  play(accepted: boolean): void {
    const audio = this.audio;
    if (!audio) return;
    for (const [frequency, from, length] of NOTES[accepted ? 'green' : 'red']) {
      const note = audio.createOscillator();
      const volume = audio.createGain();
      note.frequency.value = frequency;
      volume.gain.value = 0.08;
      note.connect(volume).connect(audio.destination);
      note.start(audio.currentTime + from);
      note.stop(audio.currentTime + from + length);
    }
  }

  close(): void {
    void this.audio?.close();
    this.audio = null;
  }
}
