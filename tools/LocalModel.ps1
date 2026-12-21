# One pinned model definition for both installation and offline startup.
param([switch]$Conversation)
if ($Conversation) {
    return @{
        Folder = 'speech-gguf'
        File = 'kanana-1.5-2.1b-instruct-2505-Q4_K_M.gguf'
        Url = 'https://huggingface.co/horongbul/kanana-1.5-2.1b-instruct-2505-GGUF/resolve/b558d1d5e5d0246dfdd693cedda858eba8a64fb4'
        Sha = '63cff72b7e963ee34e2e26df0d95441f30c3a15bf53a17ef3e4c2e16dceb9f14'
        Context = 2048
    }
}
@{
    Folder = 'qwen3-0.6b-b13368'
    File = 'Qwen3-0.6B-Q8_0.gguf'
    Url = 'https://huggingface.co/Qwen/Qwen3-0.6B-GGUF/resolve/23749fefcc72300e3a2ad315e1317431b06b590a'
    Sha = '9465e63a22add5354d9bb4b99e90117043c7124007664907259bd16d043bb031'
    Context = 512
}
