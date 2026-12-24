import { accessCode } from './access-code';

describe('accessCode', () => {
  it("devrait s'écrire comme l'application du voyageur le lit", () => {
    // Même exemple que `access_code_test.dart` : si l'un des deux change, son test tombe.
    expect(accessCode('voyageur-42', 'mot-provisoire')).toBe('JANUS1:voyageur-42\nmot-provisoire');
  });
});
