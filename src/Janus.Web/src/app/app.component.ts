import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AskComponent } from './shared/ask/ask.component';
import { ToastComponent } from './shared/components/toast/toast.component';

@Component({
  selector: 'app-root',
  imports: [AskComponent, RouterOutlet, ToastComponent],
  template: `
    <router-outlet />
    <app-ask />
    <app-toast />
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
  // Au-dessus du canevas de la ville, qui vit derrière les pages.
  styles: ':host { display: block; position: relative; z-index: 1; }'
})
export class AppComponent {}
