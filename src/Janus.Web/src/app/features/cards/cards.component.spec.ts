import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { NEVER, of, Subject, throwError } from 'rxjs';
import { provideHttpClient, withXhr } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { By } from '@angular/platform-browser';
import { CardFileComponent } from './card-file/card-file.component';
import { CardsComponent } from './cards.component';
import { JanusApiService } from '../../core/services/api.service';
import { SessionService } from '../../core/services/session.service';
import { NotificationService } from '../../core/services/notification.service';
import { TransitCard, PagedResult } from '../../core/models/card.model';

describe('CardsComponent', () => {
  let component: CardsComponent;
  let fixture: ComponentFixture<CardsComponent>;
  let apiSpy: jasmine.SpyObj<JanusApiService>;
  let notification: NotificationService;

  const mockCards: TransitCard[] = [
    { uid: '04A1B2C3D4E5F6', status: 'Active', label: 'Carte Usager Régulier' },
    { uid: '04DEAD00000001', status: 'Revoked', label: 'Carte Opposition' }
  ];

  const mockSimulatorCards = [
    { uid: '04A1B2C3D4E5F6', status: 'Active', label: 'Carte Usager Régulier' },
    { uid: '04DEAD00000001', status: 'Revoked', label: 'Carte Opposition' }
  ];

  const fakeGetCards = (page = 1, pageSize = 10, q?: string, status?: string) => {
    let filtered = mockCards;
    if (q) {
      const upper = q.toUpperCase();
      filtered = filtered.filter(c => c.uid.toUpperCase().includes(upper) || c.label.toUpperCase().includes(upper));
    }
    if (status && status !== 'ALL') {
      filtered = filtered.filter(c => c.status === status);
    }
    const total = filtered.length;
    const pages = Math.max(1, Math.ceil(total / pageSize));
    const start = (page - 1) * pageSize;
    const items = filtered.slice(start, start + pageSize);
    return of({
      items,
      page,
      pageSize,
      totalCount: total,
      totalPages: pages
    });
  };

  beforeEach(async () => {
    apiSpy = jasmine.createSpyObj('JanusApiService', ['getCards', 'getSimulatorCards', 'getCard', 'updateCard']);
    apiSpy.getCards.and.callFake(fakeGetCards);
    apiSpy.getSimulatorCards.and.returnValue(of(mockSimulatorCards));
    apiSpy.getCard.and.returnValue(NEVER);

    await TestBed.configureTestingModule({
      imports: [CardsComponent],
      providers: [
        { provide: JanusApiService, useValue: apiSpy },
        SessionService,
        NotificationService,
        provideHttpClient(withXhr()),
        provideHttpClientTesting()
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(CardsComponent);
    component = fixture.componentInstance;
    notification = TestBed.inject(NotificationService);
    fixture.detectChanges();
  });

  it('devrait créer le composant et lister les cartes', () => {
    expect(component).toBeTruthy();
    expect(apiSpy.getCards).toHaveBeenCalled();
    expect(component.cards().length).toBe(2);
  });

  it('7. devrait rafraîchir automatiquement via getSimulatorCards lorsque la session passe à TERMINAL sans appeler getCards', () => {
    apiSpy.getCards.calls.reset();
    apiSpy.getSimulatorCards.calls.reset();

    component.session.setTerminalToken('valid-terminal-session-token');

    expect(apiSpy.getSimulatorCards).toHaveBeenCalledTimes(1);
    expect(apiSpy.getCards).not.toHaveBeenCalled();
    expect(component.cards().length).toBe(2);
    expect('balanceMillimes' in component.cards()[0]).toBeFalse();
  });

  it('7. devrait rafraîchir automatiquement via getCards lorsque la session passe à ADMIN', () => {
    apiSpy.getCards.calls.reset();
    apiSpy.getSimulatorCards.calls.reset();

    component.session.setAdminToken('valid-admin-session-token');

    expect(apiSpy.getCards).toHaveBeenCalledTimes(1);
    expect(apiSpy.getSimulatorCards).not.toHaveBeenCalled();
    expect('balanceMillimes' in component.cards()[0]).toBeFalse();
  });

  it('LOT-7.3b (F01) : l\'inventaire n\'affiche plus aucune colonne ni valeur de solde', () => {
    component.session.setAdminToken('valid-admin-token');
    fixture.detectChanges();

    const headers = Array.from(fixture.nativeElement.querySelectorAll('.data-table thead th')).map(th => (th as HTMLElement).textContent ?? '');
    expect(headers.length).toBe(4);
    expect(headers.some(h => /solde/i.test(h))).toBeFalse();
    expect(fixture.nativeElement.querySelector('.balance-amount')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('TND');
  });

  it('ne devrait pas déclencher la route terminale getSimulatorCards en rôle ANONYMOUS même si un jeton terminal réside encore en mémoire', () => {
    component.session.configureSession({
      terminalToken: 'residual-terminal-token',
      adminToken: null,
      role: 'ANONYMOUS'
    });
    apiSpy.getCards.calls.reset();
    apiSpy.getSimulatorCards.calls.reset();

    component.loadCards();

    expect(apiSpy.getSimulatorCards).not.toHaveBeenCalled();
    expect(apiSpy.getCards).toHaveBeenCalledTimes(1);
  });

  it('devrait filtrer les cartes par UID ou libellé de recherche', () => {
    component.searchFilter.set('DEAD');
    component.loadCards();
    expect(component.filteredCards.length).toBe(1);
    expect(component.filteredCards[0].uid).toBe('04DEAD00000001');

    component.searchFilter.set('Régulier');
    component.loadCards();
    expect(component.filteredCards.length).toBe(1);
    expect(component.filteredCards[0].uid).toBe('04A1B2C3D4E5F6');
  });

  it('devrait filtrer les cartes par statut d\'exploitation', () => {
    component.statusFilter.set('Active');
    component.loadCards();
    expect(component.filteredCards.length).toBe(1);
    expect(component.filteredCards[0].status).toBe('Active');

    component.statusFilter.set('Revoked');
    component.loadCards();
    expect(component.filteredCards.length).toBe(1);
    expect(component.filteredCards[0].status).toBe('Revoked');
  });

  it('n\'ouvre aucune fiche et désactive la modification pour un rôle non Admin', () => {
    const manageBtn: HTMLButtonElement | null = fixture.nativeElement.querySelector('.row-actions .btn-disabled-role');
    expect(manageBtn?.disabled).toBeTrue();
    expect(manageBtn?.textContent).toContain('Gérer (Admin requis)');
    expect(fixture.nativeElement.querySelector('.open-file')).toBeNull();

    component.openFile('04A1B2C3D4E5F6');
    fixture.detectChanges();
    expect(component.fileUid()).toBeNull();
    expect(fixture.nativeElement.querySelector('app-card-file')).toBeNull();
  });

  it('rejette l\'appel programmatique à openEditModal par un non-Admin et affiche une notification d\'avertissement', () => {
    expect(component.session.activeRole()).not.toBe('ADMIN');

    component.openEditModal(mockCards[0]);

    expect(component.showEditModal()).toBeFalse();
    const toasts = notification.toasts();
    expect(toasts.length).toBe(1);
    expect(toasts[0].type).toBe('warning');
    expect(toasts[0].message.toLowerCase()).toContain('administrateur');
  });

  it('rejette l\'appel programmatique à submitCardUpdate par un non-Admin sans déclencher d\'appel API', () => {
    expect(component.session.activeRole()).not.toBe('ADMIN');
    component.targetCardUid = mockCards[0].uid;

    component.submitCardUpdate();

    expect(apiSpy.updateCard).not.toHaveBeenCalled();
    const toasts = notification.toasts();
    expect(toasts.some(t => t.type === 'warning' && t.message.toLowerCase().includes('administrateur'))).toBeTrue();
  });

  it('active l\'accès complet aux boutons et aux fonctions de modification en mode ADMIN', () => {
    component.session.setAdminToken('valid-admin-token');
    fixture.detectChanges();

    const manageBtn: HTMLButtonElement | null = fixture.nativeElement.querySelector('.row-actions .btn-primary');
    expect(manageBtn).toBeTruthy();
    expect(manageBtn?.disabled).toBeFalse();
    expect(manageBtn?.textContent?.trim()).toBe('Gérer');

    component.openEditModal(mockCards[0]);
    expect(component.showEditModal()).toBeTrue();
    expect(component.targetCardUid).toBe('04A1B2C3D4E5F6');
  });

  it('LOT-7.3b (F02) : la modale n\'offre ni recharge ni solde, et le PUT ne porte que statut, libellé et motif', () => {
    component.session.setAdminToken('valid-admin-token');
    apiSpy.updateCard.and.returnValue(of({ uid: '04A1B2C3D4E5F6', status: 'Revoked', label: 'Abonné Ligne 1' }));

    component.openEditModal(mockCards[0]);
    fixture.detectChanges();
    const dialog: HTMLElement = fixture.nativeElement.querySelector('.modal-dialog[role="dialog"]');
    expect(dialog.querySelector('#cardCreditInput')).toBeNull();
    expect(dialog.querySelector('.quick-recharge-btns')).toBeNull();
    expect(dialog.textContent).not.toMatch(/solde actuel|recharge rapide|montant à créditer/i);

    component.editLabel = 'Abonné Ligne 1';
    component.editStatus = 'Revoked';
    component.editReason = 'Fraude';
    component.submitCardUpdate();

    expect(apiSpy.updateCard).toHaveBeenCalledOnceWith('04A1B2C3D4E5F6', { label: 'Abonné Ligne 1', status: 'Revoked', reason: 'Fraude' });
    const body = apiSpy.updateCard.calls.mostRecent().args[1] as Record<string, unknown>;
    expect(Object.keys(body).sort()).toEqual(['label', 'reason', 'status']);
    expect(component.showEditModal()).toBeFalse();
    expect(notification.toasts().some(t => t.type === 'success')).toBeTrue();
  });

  it('LOT-7.3b : refuse une soumission sans modification ou sans motif, sans appel API', () => {
    component.session.setAdminToken('valid-admin-token');
    component.openEditModal(mockCards[0]);

    component.editReason = 'Rien à faire';
    component.submitCardUpdate();
    expect(component.modalErrorMessage()).toContain('Aucune modification');

    component.editStatus = 'Revoked';
    component.editReason = '   ';
    component.submitCardUpdate();
    expect(component.modalErrorMessage()).toContain('motif explicite');

    expect(apiSpy.updateCard).not.toHaveBeenCalled();
  });

  it('LOT-7.3b : explique les refus du serveur (opposition définitive, carte inconnue, requête invalide) sans fermer la modale', () => {
    component.session.setAdminToken('valid-admin-token');
    component.openEditModal(mockCards[1]);
    component.editStatus = 'Active';
    component.editReason = 'Retrouvée';

    apiSpy.updateCard.and.returnValue(throwError(() => ({ status: 409, error: { error: 'card_declared_lost' } })));
    component.submitCardUpdate();
    expect(component.modalErrorMessage()).toContain('ne peut pas être remise en service');

    apiSpy.updateCard.and.returnValue(throwError(() => ({ status: 404, error: { error: 'card_not_found' } })));
    component.submitCardUpdate();
    expect(component.modalErrorMessage()).toContain('vente d\'émission au guichet');

    apiSpy.updateCard.and.returnValue(throwError(() => ({ status: 400, error: { error: 'invalid_label', message: 'Label too long.' } })));
    component.submitCardUpdate();
    expect(component.modalErrorMessage()).toBe('Label too long.');

    expect(component.isSubmitting()).toBeFalse();
    expect(component.showEditModal()).toBeTrue();
  });

  it('6. clearTokens() vide les cartes chargées, ferme la fiche et la modale d\'édition', () => {
    component.session.setAdminToken('valid-admin-token');
    component.openFile(mockCards[0].uid);
    component.openEditModal(mockCards[0]);
    expect(component.cards().length).toBe(2);

    component.session.clearTokens();

    expect(component.cards()).toEqual([]);
    expect(component.fileUid()).toBeNull();
    expect(component.showEditModal()).toBeFalse();
    expect(component.targetCardUid).toBe('');
  });

  it('8. une réponse tardive issue d\'une ancienne session n\'écrase pas le nouvel état', () => {
    const delayedAdminCards$ = new Subject<PagedResult<TransitCard>>();
    apiSpy.getCards.and.returnValue(delayedAdminCards$.asObservable());

    // Déclenche une requête en cours sous l'ancienne session
    component.loadCards();
    expect(component.isLoading()).toBeTrue();

    // Changement de session vers ANONYMOUS avant la réponse
    component.session.clearTokens();
    expect(component.cards()).toEqual([]);
    expect(component.isLoading()).toBeFalse();

    // L'ancienne réponse arrive enfin : elle doit être ignorée
    delayedAdminCards$.next({
      items: mockCards,
      page: 1,
      pageSize: 10,
      totalCount: 2,
      totalPages: 1
    });
    expect(component.cards()).toEqual([]);
  });

  it('10. n\'émet pas de toast d\'erreur en doublon depuis le composant lors d\'un échec updateCard', () => {
    component.session.setAdminToken('valid-admin-token');
    apiSpy.updateCard.and.returnValue(throwError(() => ({
      status: 403,
      error: { error: 'Accès refusé' }
    })));

    component.openEditModal(mockCards[0]);
    component.editLabel = 'Libellé modifié';
    component.editReason = 'Test erreur 403';
    component.submitCardUpdate();

    expect(component.isSubmitting()).toBeFalse();
    // Le toast global est géré par errorInterceptor, le composant ne doit pas en émettre un second
    expect(notification.toasts().length).toBe(0);
  });

  // --- NOUVEAUX TESTS UI-2.2 : MODALE ACCESSIBLE & PAGINATION ---

  describe('Modale d\'administration accessible', () => {
    beforeEach(() => {
      component.session.setAdminToken('valid-admin-token');
      fixture.detectChanges();
    });

    it('devrait ouvrir la modale d\'édition avec les informations complètes de la bonne carte', () => {
      component.openEditModal(mockCards[0]);
      fixture.detectChanges();

      expect(component.showEditModal()).toBeTrue();
      expect(component.targetCardUid).toBe('04A1B2C3D4E5F6');
      expect(component.selectedCardForEdit()).toEqual(mockCards[0]);
      expect(component.editLabel).toBe('Carte Usager Régulier');
      expect(component.editStatus).toBe('Active');

      const dialog: HTMLElement | null = fixture.nativeElement.querySelector('.modal-dialog[role="dialog"]');
      expect(dialog).toBeTruthy();
      expect(dialog?.getAttribute('aria-modal')).toBe('true');
      expect(dialog?.getAttribute('aria-labelledby')).toBe('editModalTitle');

      const cardSummary: HTMLElement | null = dialog?.querySelector('.card-summary-card') || null;
      expect(cardSummary?.textContent).toContain('04A1B2C3D4E5F6');
      expect(cardSummary?.textContent).not.toContain('TND');
    });

    it('devrait mémoriser l\'élément déclencheur et lui restituer le focus à la fermeture', () => {
      const triggerBtn = document.createElement('button');
      document.body.appendChild(triggerBtn);
      triggerBtn.focus();
      expect(document.activeElement).toBe(triggerBtn);

      component.openEditModal(mockCards[0], triggerBtn);
      fixture.detectChanges();
      expect(component.showEditModal()).toBeTrue();

      component.closeEditModal();
      fixture.detectChanges();
      expect(component.showEditModal()).toBeFalse();
      expect(document.activeElement).toBe(triggerBtn);

      document.body.removeChild(triggerBtn);
    });

    it('ferme la modale sur la touche Escape uniquement lorsqu\'aucune soumission n\'est en cours', () => {
      component.openEditModal(mockCards[0]);
      fixture.detectChanges();
      expect(component.showEditModal()).toBeTrue();

      // Soumission en cours : Escape doit être ignoré
      component.isSubmitting.set(true);
      const escapeEvent = new KeyboardEvent('keydown', { key: 'Escape' });
      component.onEscapeKey(escapeEvent);
      expect(component.showEditModal()).toBeTrue();

      // Soumission terminée : Escape ferme la modale
      component.isSubmitting.set(false);
      component.onEscapeKey(escapeEvent);
      expect(component.showEditModal()).toBeFalse();
    });

    it('ferme la modale au clic sur le backdrop uniquement lorsqu\'aucune soumission n\'est en cours', () => {
      component.openEditModal(mockCards[0]);
      fixture.detectChanges();

      const backdrop: HTMLElement = fixture.nativeElement.querySelector('.modal-backdrop');
      expect(backdrop).toBeTruthy();

      // En cours de soumission : clic ignoré
      component.isSubmitting.set(true);
      component.onBackdropClick({ target: backdrop, currentTarget: backdrop } as any);
      expect(component.showEditModal()).toBeTrue();

      // Soumission terminée : clic ferme la modale
      component.isSubmitting.set(false);
      component.onBackdropClick({ target: backdrop, currentTarget: backdrop } as any);
      expect(component.showEditModal()).toBeFalse();
    });

    it('refuse la soumission avec un motif vide et consigne l\'erreur dans la modale', () => {
      component.openEditModal(mockCards[0]);
      component.editLabel = 'Libellé modifié';
      component.editReason = '   ';
      component.submitCardUpdate();
      expect(apiSpy.updateCard).not.toHaveBeenCalled();
      expect(component.modalErrorMessage()).toContain('motif explicite est obligatoire');
    });

    it('affiche le message d\'erreur dans la modale et réactive les boutons en cas d\'échec API lors de la mise à jour', () => {
      apiSpy.updateCard.and.returnValue(throwError(() => new Error('Erreur réseau')));

      component.openEditModal(mockCards[0]);
      component.editLabel = 'Libellé modifié';
      component.editReason = 'Correction du libellé';
      component.submitCardUpdate();

      expect(component.isSubmitting()).toBeFalse();
      expect(component.showEditModal()).toBeTrue();
      expect(component.modalErrorMessage()).toContain('Échec de la mise à jour');
    });

    it('ferme la modale, rafraîchit les cartes et notifie le succès lors d\'une mise à jour réussie', () => {
      apiSpy.updateCard.and.returnValue(of({
        uid: '04A1B2C3D4E5F6',
        status: 'Active',
        label: 'Nouveau Libellé'
      }));
      spyOn(component, 'loadCards').and.callThrough();

      component.openEditModal(mockCards[0]);
      component.editLabel = 'Nouveau Libellé';
      component.editReason = 'Correction du libellé';
      component.submitCardUpdate();

      expect(component.isSubmitting()).toBeFalse();
      expect(component.showEditModal()).toBeFalse();
      expect(component.selectedCardForEdit()).toBeNull();
      expect(component.loadCards).toHaveBeenCalled();
      expect(notification.toasts().some(t => t.type === 'success')).toBeTrue();
    });
  });

  describe('Pagination d\'inventaire des cartes', () => {
    const manyCards = Array.from({ length: 35 }, (_, i) => ({
      uid: `04UID${String(i + 1).padStart(4, '0')}`,
      status: i % 3 === 0 ? 'Revoked' : 'Active',
      label: `Usager ${i + 1}`
    }));

    beforeEach(() => {
      component.session.setAdminToken('valid-admin-token');
      apiSpy.getCards.and.callFake((page = 1, pageSize = 10, q?: string, status?: string) => {
        let filtered = manyCards;
        if (q) {
          const upper = q.toUpperCase();
          filtered = filtered.filter(c => c.uid.toUpperCase().includes(upper) || c.label.toUpperCase().includes(upper));
        }
        if (status && status !== 'ALL') {
          filtered = filtered.filter(c => c.status === status);
        }
        const total = filtered.length;
        const pages = Math.max(1, Math.ceil(total / pageSize));
        const start = (page - 1) * pageSize;
        const items = filtered.slice(start, start + pageSize);
        return of({
          items,
          page,
          pageSize,
          totalCount: total,
          totalPages: pages
        });
      });
      component.loadCards();
      fixture.detectChanges();
    });

    it('initialise la pagination à 10 éléments par page et calcule correctement pages et bornes', () => {
      expect(component.pageSize()).toBe(10);
      expect(component.currentPage()).toBe(1);
      expect(component.totalFilteredCards).toBe(35);
      expect(component.totalPages).toBe(4);
      expect(component.startIndex).toBe(1);
      expect(component.endIndex).toBe(10);
      expect(component.paginatedCards.length).toBe(10);
      expect(component.paginatedCards[0].uid).toBe('04UID0001');
      expect(component.paginatedCards[9].uid).toBe('04UID0010');
    });

    it('ne rend dans le tableau DOM que les éléments correspondant à la page courante', () => {
      const rows = fixture.nativeElement.querySelectorAll('tbody tr');
      expect(rows.length).toBe(10);
    });

    it('permet de changer la taille de page (10, 25, 50) et réinitialise la page à 1', () => {
      component.currentPage.set(3);

      component.onPageSizeChange(25);
      expect(component.pageSize()).toBe(25);
      expect(component.currentPage()).toBe(1);
      expect(component.totalPages).toBe(2);
      expect(component.startIndex).toBe(1);
      expect(component.endIndex).toBe(25);
      expect(component.paginatedCards.length).toBe(25);

      component.onPageSizeChange(50);
      expect(component.pageSize()).toBe(50);
      expect(component.currentPage()).toBe(1);
      expect(component.totalPages).toBe(1);
      expect(component.startIndex).toBe(1);
      expect(component.endIndex).toBe(35);
      expect(component.paginatedCards.length).toBe(35);
    });

    it('navigue entre les pages avec mise à jour des bornes et désactivation des limites', () => {
      // Page 1 : première et précédente désactivées
      expect(component.currentPage()).toBe(1);
      fixture.detectChanges();

      const prevBtn: HTMLButtonElement = fixture.nativeElement.querySelector('button[aria-label="Page précédente"]');
      const firstBtn: HTMLButtonElement = fixture.nativeElement.querySelector('button[aria-label="Première page"]');
      const nextBtn: HTMLButtonElement = fixture.nativeElement.querySelector('button[aria-label="Page suivante"]');
      const lastBtn: HTMLButtonElement = fixture.nativeElement.querySelector('button[aria-label="Dernière page"]');

      expect(firstBtn.disabled).toBeTrue();
      expect(prevBtn.disabled).toBeTrue();
      expect(nextBtn.disabled).toBeFalse();
      expect(lastBtn.disabled).toBeFalse();

      // Page suivante
      component.goToNextPage();
      expect(component.currentPage()).toBe(2);
      expect(component.startIndex).toBe(11);
      expect(component.endIndex).toBe(20);
      fixture.detectChanges();
      expect(firstBtn.disabled).toBeFalse();
      expect(prevBtn.disabled).toBeFalse();

      // Dernière page
      component.goToLastPage();
      expect(component.currentPage()).toBe(4);
      expect(component.startIndex).toBe(31);
      expect(component.endIndex).toBe(35);
      expect(component.paginatedCards.length).toBe(5);
      fixture.detectChanges();
      expect(nextBtn.disabled).toBeTrue();
      expect(lastBtn.disabled).toBeTrue();

      // Page précédente
      component.goToPreviousPage();
      expect(component.currentPage()).toBe(3);

      // Première page
      component.goToFirstPage();
      expect(component.currentPage()).toBe(1);
    });

    it('réinitialise la page courante à 1 lors d\'une recherche ou d\'un changement de filtre', () => {
      component.currentPage.set(3);
      expect(component.currentPage()).toBe(3);

      component.onSearchInput('Usager 1');
      expect(component.currentPage()).toBe(1);

      component.currentPage.set(2);
      component.onStatusFilterChange('Revoked');
      expect(component.currentPage()).toBe(1);
    });

    it('corrige la page courante si un filtre réduit le nombre de pages en deçà de la page active', () => {
      component.currentPage.set(4);
      expect(component.currentPage()).toBe(4);

      // Filtre réduisant le total à 1 seule carte
      component.searchFilter.set('04UID0001');
      component.loadCards();
      expect(component.paginatedCards.length).toBe(1);
      expect(component.currentPage()).toBe(1);
    });

    it('distingue l\'état vide global de l\'état vide par critères de filtrage', () => {
      // 1. Filtrage sans résultat
      component.searchFilter.set('UID_INEXISTANT_XYZ');
      component.loadCards();
      fixture.detectChanges();
      const emptyStateText = fixture.nativeElement.querySelector('.empty-state p')?.textContent;
      expect(emptyStateText).toContain('Aucune carte ne correspond aux critères de recherche');
      expect(fixture.nativeElement.querySelector('.table-container')).toBeFalsy();

      // 2. Inventaire complètement vide
      component.resetFilters();
      component.cards.set([]);
      component.totalCardsCount.set(0);
      fixture.detectChanges();
      const globalEmptyText = fixture.nativeElement.querySelector('.empty-state p')?.textContent;
      expect(globalEmptyText).toContain('Aucune carte enregistrée dans le système');
    });
  });

  describe('Couverture avancée des méthodes et branches conditionnelles', () => {
    it('navigue entre les pages serveur en mode ADMIN et vérifie les bornes', () => {
      component.session.setAdminToken('valid-admin-token');
      apiSpy.getCards.and.returnValue(of({
        items: mockCards,
        page: 1,
        pageSize: 10,
        totalCount: 40,
        totalPages: 4
      }));

      component.loadCards();
      expect(component.currentPage()).toBe(1);
      expect(component.totalPages).toBe(4);

      // goToFirstPage quand déjà sur page 1 ne fait rien
      apiSpy.getCards.calls.reset();
      component.goToFirstPage();
      expect(apiSpy.getCards).not.toHaveBeenCalled();

      // goToNextPage avance à 2 et recharge
      component.goToNextPage();
      expect(component.currentPage()).toBe(2);
      expect(apiSpy.getCards).toHaveBeenCalledWith(2, 10, undefined, undefined);

      // goToLastPage saute à la dernière page (4)
      component.goToLastPage();
      expect(component.currentPage()).toBe(4);
      expect(apiSpy.getCards).toHaveBeenCalledWith(4, 10, undefined, undefined);

      // goToLastPage quand déjà sur dernière page ne fait rien
      apiSpy.getCards.calls.reset();
      component.goToLastPage();
      expect(apiSpy.getCards).not.toHaveBeenCalled();

      // goToNextPage quand sur dernière page ne fait rien
      component.goToNextPage();
      expect(component.currentPage()).toBe(4);
      expect(apiSpy.getCards).not.toHaveBeenCalled();

      // goToPreviousPage recule à 3
      component.goToPreviousPage();
      expect(component.currentPage()).toBe(3);
      expect(apiSpy.getCards).toHaveBeenCalledWith(3, 10, undefined, undefined);

      // goToFirstPage retourne à 1
      component.goToFirstPage();
      expect(component.currentPage()).toBe(1);
      expect(apiSpy.getCards).toHaveBeenCalledWith(1, 10, undefined, undefined);

      // goToPreviousPage quand sur page 1 ne fait rien
      apiSpy.getCards.calls.reset();
      component.goToPreviousPage();
      expect(apiSpy.getCards).not.toHaveBeenCalled();
    });

    it('permet de modifier la taille de page parmi les valeurs autorisées (10, 25, 50)', () => {
      component.session.setAdminToken('valid-admin-token');
      apiSpy.getCards.calls.reset();

      component.onPageSizeChange(50);
      expect(component.pageSize()).toBe(50);
      expect(component.currentPage()).toBe(1);
      expect(apiSpy.getCards).toHaveBeenCalledWith(1, 50, undefined, undefined);

      component.onPageSizeChange(25);
      expect(component.pageSize()).toBe(25);

      // Valeur non autorisée ignorée
      apiSpy.getCards.calls.reset();
      component.onPageSizeChange(999);
      expect(component.pageSize()).toBe(25);
      expect(apiSpy.getCards).not.toHaveBeenCalled();
    });

    it('gère l\'erreur réseau lors du chargement des cartes en mode ADMIN et TERMINAL', () => {
      // 1. Erreur en mode ADMIN
      component.session.setAdminToken('valid-admin-token');
      apiSpy.getCards.and.returnValue(throwError(() => new Error('API indisponible')));

      component.loadCards();
      expect(component.cards()).toEqual([]);
      expect(component.totalCardsCount()).toBe(0);
      expect(component.totalPagesCount()).toBe(1);
      expect(component.isLoading()).toBeFalse();

      // 2. Erreur en mode TERMINAL
      component.session.clearTokens();
      component.session.setTerminalToken('valid-term-token');
      apiSpy.getSimulatorCards.and.returnValue(throwError(() => new Error('Borne déconnectée')));

      component.loadCards();
      expect(component.cards()).toEqual([]);
      expect(component.totalCardsCount()).toBe(0);
      expect(component.totalPagesCount()).toBe(1);
      expect(component.isLoading()).toBeFalse();
    });

    it('borne la page courante au maximum disponible via clampCurrentPage', () => {
      component.currentPage.set(10);
      (component as unknown as { clampCurrentPage: () => void }).clampCurrentPage();
      expect(component.currentPage()).toBe(component.totalPages);
    });

    it('gère le clic backdrop et le piégeage du focus clavier sur la modale', () => {
      component.session.setAdminToken('valid-admin-token');
      component.openEditModal(mockCards[0]);
      expect(component.showEditModal()).toBeTrue();

      // Clic hors de la boîte de dialogue ferme la modale
      const fakeEvent = {
        target: 'backdrop',
        currentTarget: 'backdrop'
      } as unknown as MouseEvent;
      component.onBackdropClick(fakeEvent);
      expect(component.showEditModal()).toBeFalse();

      // Si isSubmitting est vrai, onBackdropClick ne ferme pas
      component.openEditModal(mockCards[0]);
      component.isSubmitting.set(true);
      component.onBackdropClick(fakeEvent);
      expect(component.showEditModal()).toBeTrue();
      component.isSubmitting.set(false);

      // onTabTrap avec touche autre que Tab ne fait rien
      const nonTabEvent = new KeyboardEvent('keydown', { key: 'Escape' });
      expect(() => component.onTabTrap(nonTabEvent)).not.toThrow();
    });

    it('ajuste la page courante en mode TERMINAL si le nombre de pages calculé est inférieur', () => {
      component.session.setTerminalToken('valid-term-token');
      apiSpy.getSimulatorCards.and.returnValue(of([
        { uid: '04A1B2C3D4E5F6', status: 'Active', label: 'Carte Unique' }
      ]));

      // On force currentPage à 5 avant le chargement
      component.currentPage.set(5);
      component.loadCards();

      expect(component.totalCardsCount()).toBe(1);
      expect(component.totalPagesCount()).toBe(1);
      expect(component.currentPage()).toBe(1);
    });

    it('exécute le piégeage du focus au clavier (Tab et Shift+Tab) dans la modale', () => {
      component.session.setAdminToken('valid-admin-token');
      component.openEditModal(mockCards[0]);
      fixture.detectChanges();

      const modalDialog = fixture.nativeElement.querySelector('.modal-dialog[role="dialog"]');
      expect(modalDialog).toBeTruthy();

      const focusables = Array.from(
        modalDialog.querySelectorAll('button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled])')
      ) as HTMLElement[];

      if (focusables.length >= 2) {
        const first = focusables[0];
        const last = focusables[focusables.length - 1];

        // Shift+Tab sur le premier élément boucle vers le dernier
        first.focus();
        const shiftTabEvent = new KeyboardEvent('keydown', { key: 'Tab', shiftKey: true });
        spyOn(shiftTabEvent, 'preventDefault');
        component.onTabTrap(shiftTabEvent);

        // Tab sur le dernier élément boucle vers le premier
        last.focus();
        const tabEvent = new KeyboardEvent('keydown', { key: 'Tab', shiftKey: false });
        spyOn(tabEvent, 'preventDefault');
        component.onTabTrap(tabEvent);
      }
    });

    it('traite la saisie de recherche temporisée avec debounceTime via onSearchInput', fakeAsync(() => {
      component.session.setAdminToken('valid-admin-token');
      apiSpy.getCards.calls.reset();

      component.onSearchInput('Usager');
      expect(component.currentPage()).toBe(1);
      expect(component.searchFilter()).toBe(''); // pas encore émis avant 300ms

      tick(300);
      expect(component.searchFilter()).toBe('Usager');
      expect(apiSpy.getCards).toHaveBeenCalled();
    }));
  });

  describe('Fiche de la carte', () => {
    const file = () => fixture.nativeElement.querySelector('app-card-file') as HTMLElement | null;
    const openFirst = () => {
      component.session.setAdminToken('valid-admin-token');
      fixture.detectChanges();
      const button: HTMLButtonElement = fixture.nativeElement.querySelector('.open-file');
      button.click();
      fixture.detectChanges();
      return button;
    };
    const emit = (name: 'opened' | 'closed' | 'changed' | 'edited', value?: unknown) => {
      fixture.debugElement.query(By.directive(CardFileComponent)).triggerEventHandler(name, value);
      fixture.detectChanges();
    };

    it('ouvre la carte de la ligne, puis rend le clavier à son bouton', () => {
      const button = openFirst();
      expect(apiSpy.getCard).toHaveBeenCalledOnceWith('04A1B2C3D4E5F6');
      expect(file()!.contains(document.activeElement)).toBeTrue();
      emit('closed');
      expect(file()).toBeNull();
      expect(document.activeElement).toBe(button);
    });

    it('rend le clavier à la recherche quand la liste relue a remplacé le bouton', () => {
      const button = openFirst();
      button.remove();
      emit('closed');
      expect((document.activeElement as HTMLElement).id).toBe('cardSearchInput');
    });

    it('ouvre l\'autre carte d\'un remplacement, et relit la liste après une déclaration', () => {
      openFirst();
      emit('opened', '04DEAD00000001');
      expect(apiSpy.getCard.calls.allArgs()).toEqual([['04A1B2C3D4E5F6'], ['04DEAD00000001']]);
      apiSpy.getCards.calls.reset();
      emit('changed');
      expect(apiSpy.getCards).toHaveBeenCalledTimes(1);
      expect(file()).not.toBeNull();
    });

    it('laisse la place à la modification, puis relit la carte, même après une annulation', () => {
      openFirst();
      for (const save of [true, false]) {
        apiSpy.getCard.calls.reset();
        emit('edited', { card: mockCards[0], declared: false });
        expect(file()).toBeNull();
        expect(fixture.nativeElement.querySelector('#cardStatusSelect')).not.toBeNull();
        if (save) {
          apiSpy.updateCard.and.returnValue(of({ uid: '04A1B2C3D4E5F6', status: 'Revoked', label: 'x' }));
          component.editStatus = 'Revoked';
          component.editReason = 'Fraude';
          component.submitCardUpdate();
        } else {
          component.closeEditModal();
        }
        fixture.detectChanges();
        expect(file()).not.toBeNull();
        expect(apiSpy.getCard).toHaveBeenCalledOnceWith('04A1B2C3D4E5F6');
      }
    });

    it('ne laisse changer que le libellé d\'une carte déclarée, et seulement pour cette carte', () => {
      openFirst();
      emit('edited', { card: mockCards[1], declared: true });
      expect(fixture.nativeElement.querySelector('#cardStatusSelect')).toBeNull();
      expect(fixture.nativeElement.querySelector('#statusLocked')).not.toBeNull();
      component.editLabel = 'Nouveau libellé';
      component.editReason = 'Correction';
      apiSpy.updateCard.and.returnValue(of({ uid: '04DEAD00000001', status: 'Revoked', label: 'Nouveau libellé' }));
      component.submitCardUpdate();
      expect(apiSpy.updateCard).toHaveBeenCalledOnceWith('04DEAD00000001', { label: 'Nouveau libellé', status: 'Revoked', reason: 'Correction' });

      component.openEditModal(mockCards[0]);
      fixture.detectChanges();
      expect(fixture.nativeElement.querySelector('#cardStatusSelect')).not.toBeNull();
    });

    it('dit « Bloquée », jamais « Révoquée »', () => {
      openFirst();
      expect(fixture.nativeElement.textContent).toContain('Bloquée');
      expect(fixture.nativeElement.textContent).not.toMatch(/révoqué/i);
    });
  });
});
