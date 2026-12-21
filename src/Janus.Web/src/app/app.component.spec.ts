import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { AppComponent } from './app.component';
import { LayoutService } from './core/services/layout.service';

describe('AppComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [
        provideRouter([]),
        provideHttpClient(withXhr()),
        provideHttpClientTesting()
      ]
    }).compileComponents();
  });

  it('devrait créer le composant racine', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it('devrait avoir le titre approprié pour le démonstrateur Janus RFID', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app.title).toContain('Janus RFID Platform');
  });

  it('devrait intégrer la barre latérale, l\'en-tête et le routeur', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('app-sidebar')).toBeTruthy();
    expect(compiled.querySelector('app-header')).toBeTruthy();
    expect(compiled.querySelector('router-outlet')).toBeTruthy();
  });

  it('devrait basculer et fermer la barre latérale via ses méthodes dédiées', () => {
    const fixture = TestBed.createComponent(AppComponent);
    const app = fixture.componentInstance;
    expect(app.sidebarOpen()).toBeFalse();

    app.toggleSidebar();
    expect(app.sidebarOpen()).toBeTrue();

    app.toggleSidebar();
    expect(app.sidebarOpen()).toBeFalse();

    app.toggleSidebar();
    expect(app.sidebarOpen()).toBeTrue();

    app.closeSidebar();
    expect(app.sidebarOpen()).toBeFalse();
  });

  it('devrait retirer le menu, l\'en-tête et le pied technique d\'un écran qui demande toute la page, sans recréer l\'écran', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const root = fixture.nativeElement as HTMLElement;
    const outlet = root.querySelector('router-outlet');
    TestBed.inject(LayoutService).fullPage.set(true);
    fixture.detectChanges();
    expect(root.querySelectorAll('app-sidebar, app-header, .app-footer').length).toBe(0);
    expect(root.querySelector('router-outlet')).toBe(outlet);
    TestBed.inject(LayoutService).fullPage.set(false);
    fixture.detectChanges();
    expect(root.querySelectorAll('app-sidebar, app-header, .app-footer').length).toBe(3);
  });
});
