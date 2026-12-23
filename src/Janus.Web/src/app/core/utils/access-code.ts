/**
 * Premier accès écrit dans un code QR, lu par l'application Janus Voyageur (`AccessCode` du paquet `janus_scanner`).
 * Il ne contient pas d'adresse : un code piégé ne peut pas mener l'application vers un autre serveur.
 */
export function accessCode(login: string, temporaryPassword: string): string {
  return `JANUS1:${login}\n${temporaryPassword}`;
}
