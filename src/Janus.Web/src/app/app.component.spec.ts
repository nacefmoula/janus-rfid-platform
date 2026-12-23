import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { AskService } from './shared/ask/ask.service';
import { NotificationService } from './core/services/notification.service';

describe('AppComponent', () => {
  it('devrait montrer l\'écran demandé, une question et un message, sans rien d\'autre', () => {
    TestBed.configureTestingModule({ providers: [provideRouter([])] });
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    expect(root.querySelector('router-outlet')).not.toBeNull();
    TestBed.inject(NotificationService).success('Ligne créée', 'Elle ouvre demain');
    void TestBed.inject(AskService).open({ title: 'Fermer la ligne ?', action: 'Fermer', run: () => Promise.resolve() } as never);
    fixture.detectChanges();
    expect(root.textContent).toContain('Ligne créée');
    expect(root.textContent).toContain('Fermer la ligne ?');
  });
});
