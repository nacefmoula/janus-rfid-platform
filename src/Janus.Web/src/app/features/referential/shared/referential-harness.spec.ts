import { Type } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient, withInterceptors, withXhr } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { errorInterceptor } from '../../../core/interceptors/error.interceptor';

/** Outils des tests du référentiel : le vrai service HTTP, devant un serveur simulé. */
export class ReferentialHarness<T> {
  readonly fixture: ComponentFixture<T>;
  readonly http: HttpTestingController;

  private constructor(type: Type<T>, inputs: Record<string, unknown>) {
    this.http = TestBed.inject(HttpTestingController);
    this.fixture = TestBed.createComponent(type);
    for (const [name, value] of Object.entries(inputs)) this.fixture.componentRef.setInput(name, value);
    this.fixture.detectChanges();
  }

  static configure(): void {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withXhr(), withInterceptors([errorInterceptor])), provideHttpClientTesting()]
    });
  }

  static create<T>(type: Type<T>, inputs: Record<string, unknown> = {}): ReferentialHarness<T> {
    return new ReferentialHarness(type, inputs);
  }

  get component(): T {
    return this.fixture.componentInstance;
  }

  get root(): HTMLElement {
    return this.fixture.nativeElement as HTMLElement;
  }

  get text(): string {
    return (this.root.textContent ?? '').replace(/\s+/g, ' ');
  }

  expect(method: string, url: string): TestRequest {
    return this.http.expectOne(r => r.method === method && r.urlWithParams === url, `${method} ${url}`);
  }

  reply(method: string, url: string, body: object): TestRequest {
    const request = this.expect(method, url);
    request.flush(body);
    this.refresh();
    return request;
  }

  fail(method: string, url: string, status: number, body: object): TestRequest {
    const request = this.expect(method, url);
    request.flush(body, { status, statusText: 'Error' });
    this.refresh();
    return request;
  }

  all<E extends HTMLElement = HTMLElement>(selector: string): E[] {
    return Array.from(this.root.querySelectorAll<E>(selector));
  }

  one<E extends HTMLElement = HTMLElement>(selector: string): E {
    const element = this.root.querySelector<E>(selector);
    if (!element) throw new Error(`Élément absent : ${selector}`);
    return element;
  }

  click(selector: string, index = 0): void {
    const element = this.all(selector).at(index);
    if (!element) throw new Error(`Élément absent : ${selector} [${index}]`);
    element.click();
    this.refresh();
  }

  type(selector: string, value: string, index = 0): void {
    const element = this.all<HTMLInputElement | HTMLSelectElement>(selector).at(index);
    if (!element) throw new Error(`Élément absent : ${selector} [${index}]`);
    element.value = value;
    element.dispatchEvent(new Event(element instanceof HTMLSelectElement ? 'change' : 'input'));
    this.refresh();
  }

  refresh(): void {
    this.fixture.detectChanges();
  }

  /** Les champs ngModel écrivent leur valeur initiale dans une microtâche. */
  async settle(): Promise<void> {
    await this.fixture.whenStable();
    this.refresh();
  }
}

export const TRACE = { reason: 'Ouverture', createdBy: 'ADMIN', createdAt: '2026-12-01T08:00:00Z' };
export const INPUTS = { organization: 'DEMO-TRANSIT', serviceDay: '2026-12-15', day: '2026-12-15' };
export const BASE = '/api/organizations/DEMO-TRANSIT';
