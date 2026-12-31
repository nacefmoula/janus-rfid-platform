import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, input, output, signal, viewChild } from '@angular/core';
import { IconComponent } from '../../shared/components/icon/icon.component';

/** Proportions d'un portrait, comme sur le titre imprimé. */
const PORTRAIT = 3 / 4;

/** Photo prise au guichet : la caméra de l'ordinateur, ou un fichier s'il n'y en a pas. L'image vit dans la page seulement. */
@Component({
  selector: 'app-camera',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <video #view class="live" [hidden]="!live()" autoplay playsinline muted aria-label="Image de la caméra"></video>
    @if (problem()) {
      <p class="notice warn" role="alert" id="cameraProblem">{{ problem() }}</p>
    }
    <div class="row">
      @if (live()) {
        <button type="button" class="btn btn-primary btn-lg" id="takePhoto" [disabled]="busy()" (click)="take()">Photographier</button>
        <button type="button" class="btn" id="stopCamera" (click)="stop()">Fermer la caméra</button>
      } @else {
        <button type="button" class="btn" [class.btn-primary]="!again()" id="openCamera" [disabled]="busy()" (click)="start()"><app-icon name="person" [size]="20" />{{ busy() ? 'Vérification…' : again() ? 'Refaire la photo' : 'Ouvrir la caméra' }}</button>
        <label class="btn">Choisir une image
          <input #field type="file" id="photoFile" class="hidden-field" accept="image/jpeg,image/png" [disabled]="busy()" (change)="pick(field)" />
        </label>
      }
    </div>
  `,
  styles: `
    :host { display: grid; gap: 12px; justify-items: start; }
    .live { width: 240px; height: 320px; border-radius: 14px; background: var(--ink); object-fit: cover; transform: scaleX(-1); }
    .live[hidden] { display: none; }
    .notice { margin: 0; }
    .row { display: flex; flex-wrap: wrap; align-items: center; gap: 12px; }
    label.btn { position: relative; cursor: pointer; }
    label.btn:focus-within { outline: 3px solid var(--color-primary-focus); outline-offset: 2px; }
    .hidden-field { position: absolute; width: 1px; height: 1px; opacity: 0; }
  `
})
export class CameraComponent {
  /** Une photo est en route. */
  readonly busy = input(false);
  /** Il y a déjà une photo. */
  readonly again = input(false);
  readonly taken = output<Blob>();

  readonly live = signal(false);
  readonly problem = signal('');
  private readonly view = viewChild.required<ElementRef<HTMLVideoElement>>('view');
  private stream: MediaStream | null = null;
  private closed = false;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      this.closed = true;
      this.stop();
    });
  }

  async start(): Promise<void> {
    this.problem.set('');
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ video: { width: { ideal: 1280 }, height: { ideal: 960 }, facingMode: 'user' } });
      // La page a été quittée pendant la question du navigateur : la caméra ne reste pas allumée.
      if (this.closed) return stopTracks(stream);
      this.stream = stream;
      this.view().nativeElement.srcObject = stream;
      this.live.set(true);
    } catch {
      this.problem.set("La caméra ne s'ouvre pas : vérifiez qu'elle est branchée et que le navigateur a le droit de s'en servir. Vous pouvez aussi choisir une image.");
    }
  }

  stop(): void {
    if (this.stream) stopTracks(this.stream);
    this.stream = null;
    this.live.set(false);
  }

  /** Garde le milieu de l'image, en portrait. */
  async take(): Promise<void> {
    const video = this.view().nativeElement;
    if (!video.videoWidth) return;
    const height = video.videoHeight;
    const width = Math.min(video.videoWidth, Math.round(height * PORTRAIT));
    const canvas = document.createElement('canvas');
    [canvas.width, canvas.height] = [width, height];
    canvas.getContext('2d')!.drawImage(video, (video.videoWidth - width) / 2, 0, width, height, 0, 0, width, height);
    const picture = await new Promise<Blob | null>(resolve => canvas.toBlob(resolve, 'image/jpeg', 0.92));
    this.stop();
    if (picture) this.taken.emit(picture);
  }

  pick(field: HTMLInputElement): void {
    const chosen = field.files?.[0];
    // Le même fichier peut être choisi deux fois de suite.
    field.value = '';
    this.problem.set('');
    if (chosen) this.taken.emit(chosen);
  }
}

const stopTracks = (stream: MediaStream): void => stream.getTracks().forEach(track => track.stop());
