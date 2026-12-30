#include "NpcAutonomyComponent.h"
#include "NakApi.h"
#include "Dom/JsonObject.h"
#include "Dom/JsonValue.h"
#include "GameFramework/Actor.h"
#include "HAL/PlatformProcess.h"
#include "Interfaces/IPluginManager.h"
#include "Misc/Paths.h"
#include "Modules/ModuleManager.h"
#include "Serialization/JsonSerializer.h"
#include "Serialization/JsonWriter.h"

IMPLEMENT_MODULE(FDefaultModuleImpl, NpcAutonomy)

namespace
{
struct FNpcLibrary
{
    NakOpen Open = nullptr;
    NakApply Apply = nullptr;
    NakSave Save = nullptr;
    NakClose Close = nullptr;

    FNpcLibrary()
    {
        const TSharedPtr<IPlugin> Plugin = IPluginManager::Get().FindPlugin(TEXT("NpcAutonomy"));
        if (!Plugin.IsValid()) return;
#if PLATFORM_WINDOWS
        const TCHAR* File = TEXT("Win64/NpcAutonomyNative.dll");
#elif PLATFORM_LINUX
        const TCHAR* File = TEXT("Linux/libNpcAutonomyNative.so");
#elif PLATFORM_MAC
        const TCHAR* File = TEXT("Mac/libNpcAutonomyNative.dylib");
#else
#error Unsupported NPC platform
#endif
        const FString Path = FPaths::Combine(Plugin->GetBaseDir(), TEXT("Binaries/ThirdParty"), File);
        // Native AOT requires this module to stay loaded for the entire process.
        void* Lib = FPlatformProcess::GetDllHandle(*Path);
        if (!Lib) return;
        const auto Abi = reinterpret_cast<NakAbi>(FPlatformProcess::GetDllExport(Lib, TEXT("nak_abi")));
        if (!Abi || Abi() != 1) return;
        Open = reinterpret_cast<NakOpen>(FPlatformProcess::GetDllExport(Lib, TEXT("nak_open")));
        Apply = reinterpret_cast<NakApply>(FPlatformProcess::GetDllExport(Lib, TEXT("nak_apply")));
        Save = reinterpret_cast<NakSave>(FPlatformProcess::GetDllExport(Lib, TEXT("nak_save")));
        Close = reinterpret_cast<NakClose>(FPlatformProcess::GetDllExport(Lib, TEXT("nak_close")));
    }

    bool Ready() const { return Open && Apply && Save && Close; }
};

const FNpcLibrary& Library()
{
    static const FNpcLibrary Instance;
    return Instance;
}

TArray<TSharedPtr<FJsonValue>> FactNames(const TArray<FString>& Names)
{
    TArray<TSharedPtr<FJsonValue>> Values;
    for (const FString& Name : Names) Values.Add(MakeShared<FJsonValueString>(Name));
    return Values;
}

FString ProfileJson(const UNpcAutonomyComponent& Npc)
{
    const auto Root = MakeShared<FJsonObject>();
    Root->SetStringField(TEXT("Game"), Npc.Game);
    Root->SetStringField(TEXT("Id"), Npc.ActorId);
    Root->SetStringField(TEXT("DisplayName"), Npc.DisplayName);
    Root->SetStringField(TEXT("Voice"), Npc.Voice);
    Root->SetBoolField(TEXT("EnableActions"), Npc.bEnableActions);
    Root->SetBoolField(TEXT("RecordInteractions"), Npc.bRecordInteractions);
    Root->SetBoolField(TEXT("RecordEmotions"), Npc.bRecordEmotions);
    Root->SetBoolField(TEXT("LearnFromResults"), Npc.bLearnFromResults);
    Root->SetStringField(TEXT("Personality"), Npc.Personality);
    Root->SetStringField(TEXT("Need"), Npc.Need);
    Root->SetNumberField(TEXT("InitialNeed"), Npc.InitialNeed);
    Root->SetNumberField(TEXT("RisePerTick"), Npc.RisePerTick);
    Root->SetBoolField(TEXT("FocusSearch"), Npc.bFocusSearch);
    Root->SetNumberField(TEXT("MaxSteps"), Npc.MaxSteps);
    Root->SetNumberField(TEXT("MaxStates"), Npc.MaxStates);
    TArray<TSharedPtr<FJsonValue>> Memories;
    for (const auto& Memory : Npc.Memories)
    {
        auto Item = MakeShared<FJsonObject>();
        Item->SetStringField(TEXT("Partner"), Memory.Partner);
        Item->SetNumberField(TEXT("TrustDelta"), Memory.TrustDelta);
        Item->SetStringField(TEXT("Emotion"), Memory.Emotion);
        Item->SetNumberField(TEXT("Intensity"), Memory.Intensity);
        Memories.Add(MakeShared<FJsonValueObject>(Item));
    }
    Root->SetArrayField(TEXT("Memories"), Memories);
    TArray<TSharedPtr<FJsonValue>> Influences;
    for (const auto& Rule : Npc.Influences)
    {
        auto Item = MakeShared<FJsonObject>();
        Item->SetStringField(TEXT("Kind"), Rule.Kind);
        Item->SetBoolField(TEXT("IsEmotion"), Rule.bIsEmotion);
        Item->SetNumberField(TEXT("Points"), Rule.Points);
        Influences.Add(MakeShared<FJsonValueObject>(Item));
    }
    Root->SetArrayField(TEXT("Influences"), Influences);
    TArray<TSharedPtr<FJsonValue>> Actions;
    for (const auto& Action : Npc.Actions)
    {
        auto Item = MakeShared<FJsonObject>();
        Item->SetStringField(TEXT("Id"), Action.Id);
        Item->SetStringField(TEXT("Partner"), Action.Partner);
        Item->SetStringField(TEXT("Target"), Action.Target);
        Item->SetNumberField(TEXT("Priority"), Action.Priority);
        Item->SetNumberField(TEXT("Affinity"), Action.Affinity);
        Item->SetNumberField(TEXT("Relief"), Action.Relief);
        Item->SetNumberField(TEXT("Cooldown"), Action.Cooldown);
        Item->SetBoolField(TEXT("Available"), Action.bAvailable);
        Item->SetBoolField(TEXT("NeedsConsent"), Action.bNeedsConsent);
        Item->SetStringField(TEXT("Goal"), Action.Goal);
        Item->SetArrayField(TEXT("Requires"), FactNames(Action.Requires));
        Item->SetArrayField(TEXT("Provides"), FactNames(Action.Provides));
        Item->SetArrayField(TEXT("Consumes"), FactNames(Action.Consumes));
        Item->SetNumberField(TEXT("Cost"), Action.Cost);
        Actions.Add(MakeShared<FJsonValueObject>(Item));
    }
    Root->SetArrayField(TEXT("Actions"), Actions);
    FString Text;
    const auto Writer = TJsonWriterFactory<>::Create(&Text);
    return FJsonSerializer::Serialize(Root, Writer) ? Text : FString();
}
}

UNpcAutonomyComponent::UNpcAutonomyComponent()
{
    PrimaryComponentTick.bCanEverTick = true;
    bAutoActivate = true;
}

void UNpcAutonomyComponent::BeginPlay()
{
    Super::BeginPlay();
    SetComponentTickInterval(FMath::Max(SecondsPerTick, 0.0f));
    SetComponentTickEnabled(SecondsPerTick > 0.0f);
}

void UNpcAutonomyComponent::TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* TickFunction)
{
    Super::TickComponent(DeltaTime, TickType, TickFunction);
    if (bInitializationFailed) return;
    if (SecondsPerTick <= 0.0f || !Step(SimTick + 1)) SetComponentTickEnabled(false);
}

bool UNpcAutonomyComponent::InitializeNpc(const FString& SaveJson)
{
    if (Handle) return false;
    bInitializationFailed = true;
    if (!IsRegistered()) return false;
    if (!Library().Ready())
    {
        UE_LOG(LogTemp, Error, TEXT("NPC Autonomy native library or ABI v1 unavailable."));
        return false;
    }
    const FString Profile = ProfileJson(*this);
    const int64 Board = IsValid(SharedBoard.Get()) ? static_cast<int64>(SharedBoard->GetUniqueID()) + 1 : 0;
    NakState Result{};
    Handle = Library().Open(TCHAR_TO_UTF8(*Profile), TCHAR_TO_UTF8(*SaveJson), Board, &Result);
    if (!Handle)
    {
        UE_LOG(LogTemp, Error, TEXT("NPC Autonomy rejected profile, saved state or conflicting target."));
        return false;
    }
    if ((!Result.SupportsGoals() || !Result.SupportsPlanLimits()) && Actions.ContainsByPredicate([](const FNpcAutonomyAction& Action)
        { return !Action.Goal.IsEmpty() || Action.Requires.Num() || Action.Provides.Num() || Action.Consumes.Num(); }))
    {
        Library().Close(Handle);
        Handle = 0;
        UE_LOG(LogTemp, Error, TEXT("This NPC uses goals. Rebuild the native library from the same plugin package."));
        return false;
    }
    if (!Result.SupportsCharacterSettings() && (!bEnableActions || !bRecordInteractions || !bRecordEmotions ||
        !bLearnFromResults || Influences.Num() || !DisplayName.IsEmpty() || Voice != TEXT("natural") ||
        Memories.ContainsByPredicate([](const FNpcAutonomyMemory& Entry) { return Entry.Intensity != 0; })))
    {
        Library().Close(Handle);
        Handle = 0;
        UE_LOG(LogTemp, Error, TEXT("This NPC uses character settings. Rebuild the native library from the same plugin package."));
        return false;
    }
    bInitializationFailed = false;
    BoundCharacterId = ActorId;
    BoundName = DisplayName.IsEmpty() ? ActorId : DisplayName;
    BoundIds.Reset();
    for (const auto& Action : Actions) BoundIds.Add(Action.Id);
    ReadState(Result);
    return true;
}

void UNpcAutonomyComponent::ReadState(const NakState& State)
{
    Ticket = State.Ticket;
    SimTick = State.Tick;
    LastEventId = State.LastEvent;
    NeedLevel = State.Need;
    LastPlanBlock = static_cast<ENpcPlanBlock>(State.PlanBlock());
    Phase = static_cast<ENpcAutonomyPhase>(State.Phase);
    if (Ticket && BoundIds.IsValidIndex(State.Index)) ActionId = BoundIds[State.Index];
    else ActionId.Reset();
}

bool UNpcAutonomyComponent::Apply(NakCommand Command, int64 Number, int32 Value, int32 Rating, const FString& Key)
{
    if (!Handle) return false;
    const int64 Previous = Ticket;
    NakState Result{};
    const int32 Accepted = Library().Apply(Handle, Command, Number, Value, Rating,
        Key.IsEmpty() ? nullptr : TCHAR_TO_UTF8(*Key), &Result);
    if (Accepted < 0)
    {
        UE_LOG(LogTemp, Error, TEXT("NPC Autonomy command failed. Check the native runtime."));
        return false;
    }
    const bool Cancelled = Previous && !Result.Ticket &&
        (Command == NakCommand::Cancel || Command == NakCommand::Available || Command == NakCommand::Fact);
    const FString OldId = Cancelled ? ActionId : FString();
    ReadState(Result);
    if (Cancelled) ActionCancelled.Broadcast(OldId, Previous);
    if (Accepted && Ticket && Notified != Ticket && (Command == NakCommand::Step || Command == NakCommand::Consent))
    {
        Notified = Ticket;
        const FString Selected = ActionId;
        if (Phase == ENpcAutonomyPhase::AwaitingConsent) ConsentRequested.Broadcast(Selected, Ticket);
        else ActionStarted.Broadcast(Selected, Ticket);
    }
    return Accepted == 1;
}

bool UNpcAutonomyComponent::Step(int64 AbsoluteTick)
{
    return IsActive() && !bInitializationFailed && (Handle || InitializeNpc(FString())) && Apply(NakCommand::Step, AbsoluteTick);
}

bool UNpcAutonomyComponent::Consent(int64 RequestTicket, bool bGranted)
{
    return Apply(NakCommand::Consent, RequestTicket, bGranted);
}

bool UNpcAutonomyComponent::Finish(int64 RunningTicket, bool bSuccess, int32 Rating)
{
    return Apply(NakCommand::Finish, RunningTicket, bSuccess, Rating);
}

bool UNpcAutonomyComponent::Cancel(int64 ActiveTicket)
{
    return Apply(NakCommand::Cancel, ActiveTicket);
}

bool UNpcAutonomyComponent::SetAvailable(const FString& Id, bool bAvailable)
{
    return Apply(NakCommand::Available, 0, bAvailable, 0, Id);
}

bool UNpcAutonomyComponent::SetFact(const FString& Id, bool bPresent)
{
    return Apply(NakCommand::Fact, 0, bPresent, 0, Id);
}

bool UNpcAutonomyComponent::SetPriority(const FString& Id, int32 Priority)
{
    return Apply(NakCommand::Priority, 0, Priority, 0, Id);
}

bool UNpcAutonomyComponent::AllowRetry(const FString& Id)
{
    return Apply(NakCommand::AllowRetry, 0, 0, 0, Id);
}

bool UNpcAutonomyComponent::Observe(int64 EventId, const FString& Partner, int32 TrustDelta)
{
    return Apply(NakCommand::Observe, EventId, TrustDelta, 0, Partner);
}

bool UNpcAutonomyComponent::ObserveInteraction(int64 EventId, const FString& Partner, const FString& Kind,
    int32 TrustDelta, const FString& Emotion, int32 Intensity, int32 DecayPerTick, const FString& MemoryKey)
{
    auto Item = MakeShared<FJsonObject>();
    Item->SetStringField(TEXT("Partner"), Partner);
    Item->SetStringField(TEXT("Kind"), Kind);
    Item->SetStringField(TEXT("Emotion"), Emotion);
    Item->SetNumberField(TEXT("DecayPerTick"), DecayPerTick);
    Item->SetStringField(TEXT("MemoryKey"), MemoryKey);
    FString Text;
    auto Writer = TJsonWriterFactory<>::Create(&Text);
    return FJsonSerializer::Serialize(Item, Writer) && Apply(NakCommand::Interaction, EventId, TrustDelta, Intensity, Text);
}

bool UNpcAutonomyComponent::ShowLine(const FText& Line)
{
    if (!Handle || !IsActive() || Line.IsEmpty()) return false;
    bShowingLine = true;
    DialogueChanged.Broadcast(BoundCharacterId, BoundName, Line);
    return true;
}

void UNpcAutonomyComponent::HideLine()
{
    if (!bShowingLine) return;
    bShowingLine = false;
    DialogueChanged.Broadcast(BoundCharacterId, BoundName, FText::GetEmpty());
}

FString UNpcAutonomyComponent::CaptureJson() const
{
    if (!Handle) return FString();
    const int32 Size = Library().Save(Handle, nullptr, 0);
    if (Size <= 0) return FString();
    TArray<char> Buffer;
    Buffer.SetNumUninitialized(Size);
    if (Library().Save(Handle, Buffer.GetData(), Size) != Size || Buffer.Last() != 0) return FString();
    return FString(UTF8_TO_TCHAR(Buffer.GetData()));
}

void UNpcAutonomyComponent::Deactivate()
{
    Super::Deactivate();
    HideLine();
    if (Ticket) Cancel(Ticket);
}

void UNpcAutonomyComponent::ReleaseNpc()
{
    if (!Handle) return;
    Library().Close(Handle);
    Handle = 0;
    HideLine();
    Notified = 0;
    ReadState(NakState{});
    BoundIds.Reset();
}

void UNpcAutonomyComponent::EndPlay(const EEndPlayReason::Type Reason)
{
    ReleaseNpc();
    Super::EndPlay(Reason);
}

void UNpcAutonomyComponent::OnComponentDestroyed(bool bDestroyingHierarchy)
{
    ReleaseNpc();
    Super::OnComponentDestroyed(bDestroyingHierarchy);
}
