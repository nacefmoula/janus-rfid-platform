import { ChangeDetectionStrategy, Component, OnInit, DOCUMENT, DestroyRef, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { landingPath } from '../../core/guards/session.guards';
import { OnlineShop } from '../../core/models/online.model';
import { DemoAccount, ROLE_NAMES } from '../../core/models/session.model';
import { OnlineApiService } from '../../core/services/online-api.service';
import { SessionService } from '../../core/services/session.service';
import { LOAD_PAGE } from '../../core/utils/load-page';
import { Reading } from '../../core/utils/reading';
import { MarkComponent } from '../../shared/components/mark/mark.component';
import { NetworkPlanComponent } from './network-plan.component';
import { apiErrorCode } from '../../core/utils/api-errors';

const MESSAGES: Readonly<Record<string, string>> = {
  invalid_credentials: 'Identifiant ou mot de passe incorrect. Après plusieurs essais, patientez quelques minutes.',
  temporary_password_expired: 'Ce mot de passe provisoire a plus de trois jours : il ne sert plus. Demandez-en un nouveau, au guichet ou à votre responsable.',
  organization_suspended: 'Votre société est suspendue. Contactez l’administrateur de la plateforme.',
  invalid_second_factor_code: 'Ce code n’est pas valable. Attendez le suivant dans votre application.'
};

/** Adresse demandée avant la connexion, si elle mène bien à un écran de Janus. Les gardes vérifient ensuite le rôle. */
function insideUrl(asked: string | undefined, origin: string): URL | null {
  if (!asked?.startsWith('/') || !URL.canParse(asked, origin)) return null;
  const url = new URL(asked, origin);
  return url.origin === origin && !url.pathname.startsWith('//') ? url : null;
}

/**
 * Connexion. Le formulaire est une ligne : ses arrêts sont les champs, la rame avance à mesure qu'on les remplit et roule
 * jusqu'au terminus pendant la vérification. Le plan est un dessin de quelques kilo-octets : la page s'affiche tout de suite,
 * la ville en 3D n'est demandée qu'après.
 */
@Component({
  selector: 'app-sign-in',
  imports: [ReactiveFormsModule, RouterLink, MarkComponent, NetworkPlanComponent],
  templateUrl: './sign-in.component.html',
  styleUrl: './sign-in.component.css',
  changeDetection: ChangeDetectionStrategy.OnPush
})
export class SignInComponent implements OnInit {
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadPage = inject(LOAD_PAGE);
  private readonly origin = inject(DOCUMENT).location.origin;
  private readonly codeInput = viewChild<ElementRef<HTMLInputElement>>('codeInput');
  readonly session = inject(SessionService);

  /** Page demandée avant la connexion. */
  readonly retour = input<string>();

  readonly form = inject(FormBuilder).nonNullable.group({ login: '', password: '', code: '' });
  private readonly value = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });
  private readonly focused = signal(0);

  readonly busy = signal(false);
  readonly error = signal('');
  readonly codeAsked = signal(false);
  readonly demoAccounts = toSignal(this.session.demoAccounts(), { initialValue: [] as DemoAccount[] });
  readonly roleNames = ROLE_NAMES;
  /** Vente en ligne : la page ne propose de s'inscrire que si elle est ouverte. */
  readonly shop = new Reading<OnlineShop>();

  readonly filled = computed(() => [!!this.value().login?.trim(), !!this.value().password, !!this.value().code?.trim()]);
  readonly terminus = computed(() => (this.codeAsked() ? 3 : 2));
  /** Arrêt où se trouve la rame : le terminus pendant la vérification, sinon le champ en cours. */
  readonly position = computed(() => (this.busy() ? this.terminus() : this.focused()));
  readonly notice = computed(() => {
    if (this.error()) return '';
    if (this.session.unreachable()) return 'Le serveur ne répond pas. Vérifiez le réseau, puis rechargez la page.';
    if (this.session.givenAgain()) return "Votre accès vient d'être refait : utilisez le nouveau mot de passe. Vous n'avez rien demandé ? Signalez-le au guichet ou à votre responsable.";
    return this.session.expired() ? 'Votre session est terminée. Connectez-vous de nouveau.' : '';
  });

  private readonly online = inject(OnlineApiService);

  constructor() {
    void this.session.load().then(account => account && this.enter());
  }

  ngOnInit(): void {
    void this.shop.load(this.online.shop());
  }

  arrive(stop: number): void {
    this.focused.set(stop);
  }

  choose(account: DemoAccount): void {
    this.codeAsked.set(false);
    this.form.setValue({ login: account.login, password: account.password, code: '' });
    this.submit();
  }

  submit(): void {
    const { login, password, code } = this.form.getRawValue();
    if (this.busy()) return;
    if (!login.trim() || !password || (this.codeAsked() && !code.trim())) {
      this.error.set('Remplissez chaque champ avant d’entrer.');
      return;
    }
    this.error.set('');
    this.busy.set(true);
    this.session
      .signIn(login.trim(), password, code.trim() || null)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: () => this.enter(), error: (failure: HttpErrorResponse) => this.refuse(failure) });
  }

  /** Une page qui a déjà servi repart de zéro : la personne suivante n'y trouve rien de la précédente. */
  private enter(): void {
    const account = this.session.account()!;
    const url = (!account.pendingStep && insideUrl(this.retour(), this.origin)) || new URL(landingPath(account), this.origin);
    if (this.session.used()) this.loadPage(url.href);
    else void this.router.navigateByUrl(url.pathname + url.search);
  }

  private refuse(failure: HttpErrorResponse): void {
    this.busy.set(false);
    const code = apiErrorCode(failure);
    if (code === 'second_factor_code_required') {
      this.codeAsked.set(true);
      this.focused.set(2);
      setTimeout(() => this.codeInput()?.nativeElement.focus());
      return;
    }
    if (code === 'invalid_second_factor_code') this.form.controls.code.reset('');
    this.error.set(
      (code && MESSAGES[code]) ??
        (failure.status === 429
          ? 'Trop de tentatives. Patientez une minute.'
          : failure.status === 0 || failure.status >= 500
            ? 'Le serveur ne répond pas. Réessayez dans un instant.'
            : MESSAGES['invalid_credentials'])
    );
  }
}
