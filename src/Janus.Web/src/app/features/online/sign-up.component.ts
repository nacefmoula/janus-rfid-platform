import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { OnlineShop } from '../../core/models/online.model';
import { OnlineApiService } from '../../core/services/online-api.service';
import { SessionService } from '../../core/services/session.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { CLOCK } from '../../core/utils/clock';
import { Reading } from '../../core/utils/reading';
import { serviceDayAt } from '../../core/utils/service-day';
import { MarkComponent } from '../../shared/components/mark/mark.component';

const SHORTEST_PASSWORD = 15;

/** Inscription d'un voyageur : son identité, son mot de passe, puis l'identifiant que Janus lui donne. */
@Component({
  selector: 'app-sign-up',
  imports: [ReactiveFormsModule, RouterLink, MarkComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './sign-up.component.html',
  styleUrl: './online.shared.css'
})
export class SignUpComponent implements OnInit {
  private readonly api = inject(OnlineApiService);
  private readonly session = inject(SessionService);
  private readonly router = inject(Router);

  readonly today = serviceDayAt(inject(CLOCK)());
  readonly shop = new Reading<OnlineShop>();
  readonly form = inject(FormBuilder).nonNullable.group({
    firstName: '',
    lastName: '',
    birthDate: '',
    password: ''
  });
  readonly busy = signal(false);
  readonly error = signal('');
  /** Identifiant donné : montré seul à l'écran, tant que la personne n'a pas dit l'avoir noté. */
  readonly login = signal('');
  private readonly requestId = crypto.randomUUID();
  private password = '';

  ngOnInit(): void {
    void this.shop.load(this.api.shop());
  }

  async signUp(): Promise<void> {
    if (this.busy()) return;
    const person = this.form.getRawValue();
    if (Object.values(person).some(text => !text.trim()) || person.password.length < SHORTEST_PASSWORD) {
      this.error.set(person.password && person.password.length < SHORTEST_PASSWORD ? `Choisissez un mot de passe de ${SHORTEST_PASSWORD} caractères au moins : trois ou quatre mots suffisent.` : 'Remplissez chaque champ.');
      return;
    }
    const { firstName, lastName, birthDate, password } = person;
    await this.attempt(async () => {
      const { login } = await firstValueFrom(this.api.signUp({ requestId: this.requestId, firstName: firstName.trim(), lastName: lastName.trim(), birthDate, password }));
      this.password = password;
      this.login.set(login);
    });
  }

  /** L'identifiant est noté : la session s'ouvre et le dossier commence. */
  async start(): Promise<void> {
    await this.attempt(async () => {
      await firstValueFrom(this.session.signIn(this.login(), this.password, null));
      await this.router.navigateByUrl('/voyageur/abonnement');
    });
  }

  private async attempt(work: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await work();
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }
}
