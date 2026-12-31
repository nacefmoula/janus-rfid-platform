import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { PASS_PRESENTATIONS, PassPresentation, TrialPass, TrialPassResult } from '../../core/models/terminal-simulator.model';
import { NetworkService } from '../../core/services/network.service';
import { WorkshopApiService } from '../../core/services/workshop-api.service';
import { apiErrorMessage } from '../../core/utils/api-errors';
import { LightSound } from '../../core/utils/light-sound';
import { refusalName } from '../../core/utils/refusals';
import { formatDay } from '../../core/utils/service-day';
import { PASS_RULE_STEPS, failedPassStep } from '../../core/utils/validation-rule';
import { IconComponent } from '../../shared/components/icon/icon.component';

/** Le lecteur de codes d'un bus : un vrai titre signé, la vraie règle de la borne, et le feu tel que le voyageur le verrait. */
@Component({
  selector: 'app-pass-trial',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './pass-trial.component.html',
  styleUrls: ['./workshop.component.css', './pass-trial.component.css']
})
export class PassTrialComponent implements OnInit {
  readonly network = inject(NetworkService);
  private readonly api = inject(WorkshopApiService);
  private readonly sound = new LightSound();

  readonly passes = signal<readonly TrialPass[] | null>(null);
  readonly chosen = signal<number | null>(null);
  readonly presentation = signal<PassPresentation>('PHONE');
  readonly lineCode = signal('');
  readonly stopCode = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly result = signal<TrialPassResult | null>(null);

  readonly presentations = PASS_PRESENTATIONS;
  readonly rule = PASS_RULE_STEPS;
  readonly formatDay = formatDay;
  readonly line = computed(() => this.network.line(this.lineCode()));
  readonly answer = computed(() => {
    const signal = this.result()?.signal;
    return signal && refusalName(signal.reason);
  });
  readonly stoppedAt = computed(() => {
    const signal = this.result()?.signal;
    return signal ? failedPassStep(signal.accepted, signal.reason) : null;
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => this.sound.close());
  }

  ngOnInit(): void {
    void this.open();
  }

  chooseLine(code: string): void {
    this.lineCode.set(code);
    this.stopCode.set(this.network.line(code)?.sections[0]?.code ?? '');
    this.result.set(null);
  }

  choosePass(passId: number): void {
    this.chosen.set(passId);
    this.result.set(null);
  }

  choosePresentation(value: PassPresentation): void {
    this.presentation.set(value);
    this.result.set(null);
  }

  async present(): Promise<void> {
    const passId = this.chosen();
    if (passId === null || this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.result.set(null);
    this.sound.prepare();
    try {
      const result = await firstValueFrom(this.api.scan({ passId, presentation: this.presentation(), lineId: this.lineCode(), sectionId: this.stopCode() }));
      this.result.set(result);
      this.sound.play(result.signal.accepted);
    } catch (error) {
      this.error.set(apiErrorMessage(error));
    } finally {
      this.busy.set(false);
    }
  }

  private async open(): Promise<void> {
    await this.network.load();
    this.chooseLine(this.network.lines()[0]?.lineCode ?? '');
    try {
      const passes = await firstValueFrom(this.api.passes());
      this.passes.set(passes);
      this.chosen.set(passes[0]?.passId ?? null);
    } catch (error) {
      this.passes.set([]);
      this.error.set(apiErrorMessage(error));
    }
  }
}
