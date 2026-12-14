using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Janus.Api.Migrations
{
    /// <summary>
    /// Lot 7.3b (ADR-010, R4) : le porte-monnaie est retiré et son historique figé, sans rien supprimer. Le journal comptable
    /// (<c>WalletLedgerEntries</c>) et les débits (<c>FareTransactions</c>) deviennent en lecture seule, et le solde des
    /// cartes (<c>Cards.BalanceMillimes</c>) ne change plus : une nouvelle carte a un solde nul. Les déclencheurs protègent
    /// contre l'erreur et l'accident (y compris via janus_app), pas contre un propriétaire ou un superutilisateur malveillant
    /// qui les désactiverait. Droits de janus_runtime : SELECT seul sur les deux tables figées et plus d'UPDATE sur
    /// <c>Cards.BalanceMillimes</c> ; le provisionneur et le script d'initialisation appliquent la même règle
    /// (<c>v_read_only_tables</c>, <c>v_column_updates</c>). Aucune donnée modifiée, aucun déclencheur désactivé.
    /// </summary>
    public partial class FreezeLegacyWallet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(FreezeSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DROP TRIGGER IF EXISTS trg_freeze_card_balance ON ""Cards"";
DROP FUNCTION IF EXISTS freeze_card_balance();
DROP TRIGGER IF EXISTS trg_freeze_fare_transactions_truncate ON ""FareTransactions"";
DROP TRIGGER IF EXISTS trg_freeze_fare_transactions ON ""FareTransactions"";
DROP TRIGGER IF EXISTS trg_freeze_wallet_ledger_insert ON ""WalletLedgerEntries"";
DROP FUNCTION IF EXISTS freeze_legacy_wallet_table();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('GRANT INSERT ON TABLE public.""WalletLedgerEntries"" TO %I', v_runtime_user);
        EXECUTE format('GRANT INSERT ON TABLE public.""FareTransactions"" TO %I', v_runtime_user);
        EXECUTE format('GRANT UPDATE (""BalanceMillimes"") ON TABLE public.""Cards"" TO %I', v_runtime_user);
    END IF;
END $$;
");
        }

        private const string FreezeSql = @"
CREATE OR REPLACE FUNCTION freeze_legacy_wallet_table()
RETURNS TRIGGER AS $$
BEGIN
    RAISE EXCEPTION '% is frozen since lot 7.3b (wallet removed): read-only history.', TG_TABLE_NAME
        USING ERRCODE = 'integrity_constraint_violation';
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_freeze_wallet_ledger_insert BEFORE INSERT ON ""WalletLedgerEntries""
    FOR EACH ROW EXECUTE FUNCTION freeze_legacy_wallet_table();

CREATE TRIGGER trg_freeze_fare_transactions BEFORE INSERT OR UPDATE OR DELETE ON ""FareTransactions""
    FOR EACH ROW EXECUTE FUNCTION freeze_legacy_wallet_table();
CREATE TRIGGER trg_freeze_fare_transactions_truncate BEFORE TRUNCATE ON ""FareTransactions""
    FOR EACH STATEMENT EXECUTE FUNCTION freeze_legacy_wallet_table();

CREATE OR REPLACE FUNCTION freeze_card_balance()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP = 'INSERT' AND NEW.""BalanceMillimes"" <> 0 THEN
        RAISE EXCEPTION 'Cards no longer carry money since lot 7.3b: a new card has a zero balance.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    IF TG_OP = 'UPDATE' AND NEW.""BalanceMillimes"" IS DISTINCT FROM OLD.""BalanceMillimes"" THEN
        RAISE EXCEPTION 'The historical card balance is frozen since lot 7.3b.'
            USING ERRCODE = 'integrity_constraint_violation';
    END IF;
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_freeze_card_balance BEFORE INSERT OR UPDATE OF ""BalanceMillimes"" ON ""Cards""
    FOR EACH ROW EXECUTE FUNCTION freeze_card_balance();

DO $$
DECLARE
    v_runtime_user text := COALESCE(NULLIF(current_setting('janus.runtime_user', true), ''), 'janus_runtime');
BEGIN
    IF EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = v_runtime_user) THEN
        EXECUTE format('REVOKE INSERT ON TABLE public.""WalletLedgerEntries"" FROM %I', v_runtime_user);
        EXECUTE format('REVOKE INSERT ON TABLE public.""FareTransactions"" FROM %I', v_runtime_user);
        EXECUTE format('REVOKE UPDATE (""BalanceMillimes"") ON TABLE public.""Cards"" FROM %I', v_runtime_user);
    END IF;
END $$;
";
    }
}
