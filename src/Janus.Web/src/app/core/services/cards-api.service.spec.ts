import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { CardsApiService } from './cards-api.service';

describe('CardsApiService', () => {
  let api: CardsApiService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(CardsApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('devrait n\'envoyer que les filtres choisis', () => {
    api.getCards(1, 25, '', null).subscribe();
    expect(http.expectOne('/api/cards?page=1&pageSize=25').request.method).toBe('GET');
    api.getCards(2, 25, '04A B', 'Revoked').subscribe();
    expect(http.expectOne(r => r.urlWithParams === '/api/cards?page=2&pageSize=25&q=04A%20B&status=Revoked').request.method).toBe('GET');
  });

  it('devrait protéger l\'adresse d\'un numéro saisi à la main', () => {
    api.getCard('../sales?x=1').subscribe();
    expect(http.expectOne('/api/cards/..%2Fsales%3Fx%3D1').request.method).toBe('GET');
    api.getCardLedger('04 AA').subscribe();
    expect(http.expectOne('/api/cards/04%20AA/ledger').request.method).toBe('GET');
  });

  it('devrait changer le libellé ou l\'état avec un motif', () => {
    api.updateCard('04AA', { status: 'Revoked', reason: 'Trouvée dans le bus' }).subscribe();
    const request = http.expectOne('/api/cards/04AA');
    expect([request.request.method, request.request.body]).toEqual(['PUT', { status: 'Revoked', reason: 'Trouvée dans le bus' }]);
  });
});
