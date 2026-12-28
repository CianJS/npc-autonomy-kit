# One pinned model definition for both installation and offline startup.
param([switch]$Conversation, [string]$Directory)
$spec = if ($Conversation) {
    @{
        Folder = 'speech-gguf'
        File = 'kanana-1.5-2.1b-instruct-2505-Q4_K_M.gguf'
        Url = 'https://huggingface.co/horongbul/kanana-1.5-2.1b-instruct-2505-GGUF/resolve/b558d1d5e5d0246dfdd693cedda858eba8a64fb4'
        Sha = '63cff72b7e963ee34e2e26df0d95441f30c3a15bf53a17ef3e4c2e16dceb9f14'
        Context = 2048
    }
} else {
    @{
        Folder = 'qwen3-0.6b-b13368'
        File = 'Qwen3-0.6B-Q8_0.gguf'
        Url = 'https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/resolve/23749fefcc72300e3a2ad315e1317431b06b590a'
        Sha = '9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031'
        Context = 512
    }
}

# Default model folders share one Vulkan runtime. A custom installation stays self-contained.
$data = if ($IsLinux -or $IsMacOS) { [Environment]::GetFolderPath('LocalApplicationData', 'DoNotVerify') } else { $env:LOCALAPPDATA }
$root = Join-Path $data 'CianJS/NpcAutonomy'
$default = Join-Path $root $spec.Folder
if (!$Directory) { $Directory = $default }
$spec.Directory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Directory)
$spec.RuntimeRoot = if ($spec.Directory -eq $default) { $root } else { $spec.Directory }
$spec.Vulkan = Join-Path $spec.RuntimeRoot 'vulkan-b13368'
$spec.RuntimeFiles = @{
    'llama-server.exe' = '489ac235aecb3e3778bc2d42dec27d9eb06079cffbd9471a3d20dc97dd68fae2'
    'llama-server-impl.dll' = '31923b72b5b436294df62dc2804ece4bbffc30228166bc0cad6b9e3f63b6703c'
}
$spec.VulkanSha = '9eed4cc83f20c1d04f8085b8a2fb0aa6f33ab3eec24de43b8a4f1efbacbdc3fd'
$spec
