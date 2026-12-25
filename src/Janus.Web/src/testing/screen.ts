import { inject, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { AppComponent } from '../app/app.component';
import { routes } from '../app/app.routes';
import { CityService } from '../app/city/city.service';
import { errorInterceptor } from '../app/core/interceptors/error.interceptor';
import { sessionInterceptor } from '../app/core/interceptors/session.interceptor';
import { AccountRole, AccountSession } from '../app/core/models/session.model';
import { NotificationService } from '../app/core/services/notification.service';
import { CLOCK } from '../app/core/utils/clock';
import { LOAD_PAGE } from '../app/core/utils/load-page';
import { TODAY } from './answers/network';
import { Dom, read } from './dom';
import { FakeCity } from './fake-city';
import { WITHOUT_3D } from './flat';
import { Answers, FakeServer, fakeServer } from './server';
import { THIS_BROWSER, sessionOf } from './session';

const TICKS = 5;

/** Une page de test ne se recharge pas : elle suit l'adresse, et la garde. */
function loadInPlace(router: Router, loaded: string[]): (url: string) => void {
  return address => {
    const url = new URL(address);
    loaded.push(address);
    void router.navigateByUrl(url.pathname + url.search);
  };
}

/** Toute l'application, ouverte à une adresse par une personne connectée, devant un serveur de test et une ville de papier. */
export class Screen extends Dom {
  private constructor(
    private readonly fixture: ComponentFixture<AppComponent>,
    readonly server: FakeServer,
    readonly city: FakeCity,
    /** Adresses chargées en entier, comme par le navigateur. */
    readonly loaded: readonly string[]
  ) {
    super();
  }

  static async open(role: AccountRole | null, path: string, answers: Answers, change: Partial<AccountSession> = {}): Promise<Screen> {
    const city = new FakeCity();
    const loaded: string[] = [];
    TestBed.configureTestingModule({
      providers: [
        WITHOUT_3D,
        provideRouter(routes, withComponentInputBinding()),
        provideHttpClient(withInterceptors([sessionInterceptor, errorInterceptor, fakeServer])),
        { provide: CLOCK, useValue: () => new Date(`${TODAY}T18:30:00Z`) },
        { provide: LOAD_PAGE, useFactory: () => loadInPlace(inject(Router), loaded) },
        {
          provide: CityService,
          useValue: { availability: signal('ready'), progress: signal(1), tooSlow: signal(false), open: () => Promise.resolve(city), toMeters: (x: number, y: number) => [x, y] }
        }
      ]
    });
    const server = TestBed.inject(FakeServer).refuse('GET /api/online/catalog', 404, 'online_sales_closed').use({ 'GET /api/session': role && sessionOf(role, change), 'GET /api/account/devices': [THIS_BROWSER] }).use(answers);
    const screen = new Screen(TestBed.createComponent(AppComponent), server, city, loaded);
    await screen.go(path);
    return screen;
  }

  get root(): HTMLElement {
    return this.fixture.nativeElement as HTMLElement;
  }

  /** Adresse affichée. */
  get url(): string {
    return decodeURIComponent(TestBed.inject(Router).url);
  }

  /** Messages montrés en bas de l'écran. */
  get toasts(): string[] {
    return TestBed.inject(NotificationService).toasts().map(toast => `${toast.title} : ${toast.message}`);
  }

  async go(path: string): Promise<void> {
    await TestBed.inject(Router).navigateByUrl(path);
    await this.settle();
  }

  refresh(): void {
    this.fixture.detectChanges();
  }

  /** Laisse passer ce qui est déjà en route : réponses, promesses, écrans chargés à la demande. */
  async settle(delay = 0): Promise<void> {
    const { currentNavigation } = TestBed.inject(Router);
    for (let tick = 0; tick < TICKS || currentNavigation(); tick++) {
      await new Promise(resolve => setTimeout(resolve, delay));
      this.refresh();
    }
    // La taille d'un dessin n'est connue qu'une fois la page mise en place.
    await new Promise(resolve => requestAnimationFrame(resolve));
    await new Promise(resolve => setTimeout(resolve));
    this.refresh();
  }

  async press(selector: string, index = 0): Promise<void> {
    this.click(selector, index);
    await this.settle();
  }

  /** Clique sur le bouton, le lien ou l'onglet qui porte ce texte. */
  async pressText(text: string, within = 'button, a, summary, label'): Promise<void> {
    const matches = this.all(within).filter(element => read(element) === text || element.getAttribute('aria-label') === text);
    const element = matches[0] ?? this.all(within).find(candidate => read(candidate).includes(text));
    if (!element) throw new Error(`Rien à presser : « ${text} » parmi ${this.texts(within).join(' | ')}`);
    element.click();
    this.refresh();
    await this.settle();
  }

  async write(selector: string, value: string, index = 0): Promise<void> {
    this.type(selector, value, index);
    await this.settle();
  }

  /** Répond à la question ouverte : les champs par leur nom, puis le bouton. */
  async answer(values: Readonly<Record<string, string>> = {}): Promise<void> {
    for (const [id, value] of Object.entries(values)) {
      const field = this.one<HTMLInputElement>(`app-ask [name="${id}"]`);
      if (field.type === 'checkbox') field.click();
      else this.type(`app-ask [name="${id}"]`, value);
    }
    await this.settle();
    this.click('app-ask button[type=submit]');
    await this.settle();
  }
}
