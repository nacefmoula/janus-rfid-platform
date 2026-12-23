#!/usr/bin/env python3
"""Installation d'une version (scripts/deploy.sh), avec de faux « docker » et « gh » qui notent ce qu'on leur demande.

    python3 tests/test_deploy.py
"""
import os
import stat
import subprocess
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "scripts" / "deploy.sh"
FAKE = """#!/bin/sh
echo "{name} ${{JANUS_VERSION:-}} $*" >> "$CALLS"
case "{name} ${{JANUS_VERSION:-}} $*" in $BREAKS) exit 1 ;; esac
"""


class Deployment(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)
        self.calls = self.folder / "calls"
        self.settings = self.folder / "production.env"
        for name in ("docker", "gh"):
            tool = self.folder / name
            tool.write_text(FAKE.format(name=name))
            tool.chmod(0o755)

    def deploy(self, *arguments, installed=None, breaks="rien"):
        """Lance l'installation ; `breaks` est le motif des commandes qui échouent."""
        self.calls.write_text("")
        self.settings.write_text("WEB_NAMES=janus.example.tn\n" + (f"JANUS_VERSION={installed}\n" if installed else ""))
        self.settings.chmod(0o600)
        environment = {**os.environ, "PATH": f"{self.folder}:{os.environ['PATH']}", "CALLS": str(self.calls),
                       "BREAKS": breaks, "JANUS_ENV_FILE": str(self.settings)}
        done = subprocess.run([SCRIPT, *arguments], env=environment, capture_output=True, text=True)
        return done.returncode, done.stderr

    def steps(self):
        """Ce qui a été demandé, dans l'ordre : outil, version, action."""
        actions = ("attestation", "pull", "backup", "logs", "up")
        return [(line.split()[0], next((w for w in line.split()[1:] if w[0].isdigit()), ""), next(a for a in actions if f" {a}" in line))
                for line in self.calls.read_text().splitlines()]

    def test_a_new_version_is_proved_saved_and_started(self):
        code, _ = self.deploy("1.4.0", installed="1.3.2")
        self.assertEqual(0, code)
        self.assertEqual([
            ("gh", "", "attestation"), ("gh", "", "attestation"),
            ("docker", "1.4.0", "pull"), ("docker", "1.3.2", "backup"), ("docker", "1.4.0", "up")], self.steps())
        self.assertEqual("WEB_NAMES=janus.example.tn\nJANUS_VERSION=1.4.0\n", self.settings.read_text())
        self.assertEqual(0o600, stat.S_IMODE(self.settings.stat().st_mode))

    def test_the_first_installation_has_nothing_to_save(self):
        self.assertEqual(0, self.deploy("1.0.0")[0])
        self.assertNotIn("backup", [action for _, _, action in self.steps()])

    def test_an_image_of_unknown_origin_is_never_downloaded(self):
        code, error = self.deploy("1.4.0", installed="1.3.2", breaks="gh*janus-web*")
        self.assertNotEqual(0, code)
        self.assertIn("janus-web 1.4.0 ne vient pas", error)
        self.assertEqual({"gh"}, {tool for tool, _, _ in self.steps()})

    def test_nothing_changes_when_the_backup_fails(self):
        self.assertNotEqual(0, self.deploy("1.4.0", installed="1.3.2", breaks="docker*backup*")[0])
        self.assertNotIn("up", [action for _, _, action in self.steps()])
        self.assertIn("JANUS_VERSION=1.3.2", self.settings.read_text())

    def test_a_version_that_does_not_start_gives_its_place_back(self):
        code, error = self.deploy("1.4.0", installed="1.3.2", breaks="docker\\ 1.4.0*up\\ *")
        self.assertNotEqual(0, code)
        self.assertEqual(("docker", "1.3.2", "up"), self.steps()[-1])
        self.assertIn("Janus 1.3.2 est de nouveau en service", error)
        self.assertIn("JANUS_VERSION=1.3.2", self.settings.read_text())

    def test_a_wrong_version_is_refused_before_anything(self):
        for version in ("", "latest", "1.4", "v1.4.0", "1.4.0;id"):
            self.assertNotEqual(0, self.deploy(version, installed="1.3.2")[0], version)
            self.assertEqual("", self.calls.read_text())


if __name__ == "__main__":
    unittest.main()
