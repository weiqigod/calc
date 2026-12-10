class Calc < Formula
  desc "Command-line scientific calculator with units, calculus, linear algebra, autodiff, and plotting"
  homepage "https://github.com/calc-lang/calc"
  version "2.0.0"
  license "MIT"

  on_macos do
    on_arm do
      url "https://github.com/calc-lang/calc/releases/download/v#{version}/calc-#{version}-osx-arm64.tar.gz"
      sha256 "REPLACE_WITH_OSX_ARM64_SHA256"
    end
  end

  on_linux do
    on_intel do
      url "https://github.com/calc-lang/calc/releases/download/v#{version}/calc-#{version}-linux-x64.tar.gz"
      sha256 "REPLACE_WITH_LINUX_X64_SHA256"
    end

    on_arm do
      url "https://github.com/calc-lang/calc/releases/download/v#{version}/calc-#{version}-linux-arm64.tar.gz"
      sha256 "REPLACE_WITH_LINUX_ARM64_SHA256"
    end
  end

  def install
    bin.install "calc"
  end

  test do
    assert_equal "4", shell_output("#{bin}/calc -e '2 + 2'").strip
    uncertain = shell_output("#{bin}/calc -e '(10 +- 0.1) m / (2 +- 0.05) s'").strip
    assert_includes uncertain, "5 ± 0.1346"
    assert_includes uncertain, "m/s"
  end
end
