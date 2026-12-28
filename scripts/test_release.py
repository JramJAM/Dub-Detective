"""Offline release gate tests. All outbound calls are mocked."""
import hashlib
import os
from pathlib import Path
import runpy
import unittest
from unittest.mock import patch

release = runpy.run_path(str(Path(__file__).with_name("release.py")))
TAG = "20261228"
SHA = "a" * 40
REPO = dict(id=1512930849, visibility="public", private=False)
DRAFT = dict(tag_name=TAG, name=TAG, target_commitish=SHA, draft=True, prerelease=False)


class ReleaseTests(unittest.TestCase):
    def setUp(self):
        self.globals = release["main"].__globals__
        self.api = self.enterContext(patch.dict(self.globals))
        mock = self.enterContext(patch("subprocess.run"))
        self.run_command = mock
        self.enterContext(patch.dict(os.environ, GITHUB_EVENT_NAME="push", GITHUB_REF_TYPE="tag",
                                     GITHUB_REF_NAME=TAG, GITHUB_SHA=SHA, DRAFT_ID="1",
                                     GITHUB_REPOSITORY=release["REPO"]))

    def test_refusals(self):
        for tag in ("v1", "20260230", "2026123"):
            with self.assertRaises((RuntimeError, ValueError)):
                release["validate"](tag, SHA)
        for responses in ([dict(REPO, visibility=v)] for v in ("private", "internal", None)):
            self.globals["api"] = unittest.mock.Mock(side_effect=responses)
            with self.assertRaises(RuntimeError):
                release["validate"](TAG, SHA)
        for tail in ([dict(sha="moved")], [dict(sha=SHA), dict(status="diverged")],
                     [dict(sha=SHA), dict(status="identical"), [[DRAFT]]]):
            self.globals["api"] = unittest.mock.Mock(side_effect=[REPO, *tail])
            with self.assertRaises(RuntimeError):
                release["main"]("draft")

    def test_publish(self):
        good = [dict(name=release["name"](p, TAG), state="uploaded", size=3, id=i,
                     digest="sha256:" + hashlib.sha256(b"abc").hexdigest())
                for i, p in enumerate(("Windows", "Linux"))]
        def download(cmd, stdout, check):
            stdout.write(b"abc")
        self.run_command.side_effect = download
        checks = [REPO, dict(sha=SHA), dict(status="identical")]
        for assets in (good[:1], good * 2, [good[0], dict(good[1], digest="wrong")]):
            self.globals["api"] = unittest.mock.Mock(side_effect=[*checks, dict(DRAFT, assets=assets)])
            with self.assertRaises(RuntimeError):
                release["main"]("publish")
        stage = dict(DRAFT, assets=good)
        self.globals["api"] = unittest.mock.Mock(side_effect=[
            *checks, stage, *checks, stage, dict(stage, draft=False)])
        release["main"]("publish")
        self.globals["api"].assert_called_with("/releases/1", "-X", "PATCH", "-F", "draft=false")


if __name__ == "__main__":
    unittest.main()
