#pragma once

#include "CoreMinimal.h"
#include "Components/ActorComponent.h"
#include "NpcAutonomyComponent.generated.h"

enum class NakCommand : int32;
struct NakState;

UENUM(BlueprintType)
enum class ENpcAutonomyPhase : uint8
{
    Idle, AwaitingConsent, Running
};

UENUM(BlueprintType)
enum class ENpcPlanBlock : uint8
{
    None, NoRoute, BudgetExhausted
};

USTRUCT(BlueprintType)
struct NPCAUTONOMY_API FNpcAutonomyMemory
{
    GENERATED_BODY()

    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") FString Partner;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="-100", ClampMax="100")) int32 TrustDelta = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") FString Emotion;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="0", ClampMax="100")) int32 Intensity = 0;
};

USTRUCT(BlueprintType)
struct NPCAUTONOMY_API FNpcPartnerInfluence
{
    GENERATED_BODY()

    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") FString Kind;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") bool bIsEmotion = false;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="-100", ClampMax="100")) int32 Points = 10;
};

USTRUCT(BlueprintType)
struct NPCAUTONOMY_API FNpcAutonomyAction
{
    GENERATED_BODY()

    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") FString Id;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") FString Target;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") FString Partner;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="-100", ClampMax="100")) int32 Priority = 10;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="-100", ClampMax="100")) int32 Affinity = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="0", ClampMax="100")) int32 Relief = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC", meta=(ClampMin="0")) int32 Cooldown = 1;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") bool bNeedsConsent = false;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC") bool bAvailable = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning") FString Goal;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning") TArray<FString> Requires;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning") TArray<FString> Provides;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning") TArray<FString> Consumes;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning", meta=(ClampMin="1")) int32 Cost = 1;
};

DECLARE_DYNAMIC_MULTICAST_DELEGATE_TwoParams(FNpcAutonomyEvent, const FString&, ActionId, int64, Ticket);
DECLARE_DYNAMIC_MULTICAST_DELEGATE_ThreeParams(FNpcAutonomyLine, const FString&, CharacterId, const FString&, Speaker, const FText&, Text);

UCLASS(ClassGroup=(AI), meta=(BlueprintSpawnableComponent))
class NPCAUTONOMY_API UNpcAutonomyComponent : public UActorComponent
{
    GENERATED_BODY()

public:
    UNpcAutonomyComponent();

    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") FString Game = TEXT("game");
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") FString ActorId = TEXT("npc");
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") FString DisplayName;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") FString Voice = TEXT("natural");
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") bool bEnableActions = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") bool bRecordInteractions = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") bool bRecordEmotions = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") bool bLearnFromResults = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") TArray<FNpcPartnerInfluence> Influences;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") FString Personality = TEXT("steady");
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") FString Need;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile", meta=(ClampMin="0", ClampMax="100")) int32 InitialNeed = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile", meta=(ClampMin="-100", ClampMax="100")) int32 RisePerTick = 0;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") TArray<FNpcAutonomyMemory> Memories;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Profile") TArray<FNpcAutonomyAction> Actions;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning") bool bFocusSearch = true;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning", meta=(ClampMin="1", ClampMax="512")) int32 MaxSteps = 16;
    UPROPERTY(EditAnywhere, BlueprintReadWrite, Category="NPC|Planning", meta=(ClampMin="1", ClampMax="512")) int32 MaxStates = 64;
    /** Pick the same level actor for NPCs competing for exclusive targets. */
    UPROPERTY(EditInstanceOnly, BlueprintReadWrite, Category="NPC|Profile") TObjectPtr<AActor> SharedBoard;
    /** Set to zero before BeginPlay when the game calls Step itself. */
    UPROPERTY(EditAnywhere, BlueprintReadOnly, Category="NPC|Profile", meta=(ClampMin="0")) float SecondsPerTick = 1.0f;

    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") FString ActionId;
    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") int64 Ticket = 0;
    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") int64 SimTick = 0;
    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") int64 LastEventId = 0;
    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") ENpcAutonomyPhase Phase = ENpcAutonomyPhase::Idle;
    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") int32 NeedLevel = 0;
    UPROPERTY(BlueprintReadOnly, Transient, DuplicateTransient, Category="NPC|State") ENpcPlanBlock LastPlanBlock = ENpcPlanBlock::None;

    UPROPERTY(BlueprintAssignable, Category="NPC") FNpcAutonomyEvent ConsentRequested;
    UPROPERTY(BlueprintAssignable, Category="NPC") FNpcAutonomyEvent ActionStarted;
    UPROPERTY(BlueprintAssignable, Category="NPC") FNpcAutonomyEvent ActionCancelled;
    /** Route to a UMG widget. An empty line dismisses this character only. */
    UPROPERTY(BlueprintAssignable, Category="NPC|Dialogue") FNpcAutonomyLine DialogueChanged;
    UFUNCTION(BlueprintCallable, Category="NPC|Dialogue") bool ShowLine(const FText& Line);
    UFUNCTION(BlueprintCallable, Category="NPC|Dialogue") void HideLine();

    /** Call once before the first Step. Leave SaveJson empty for a new game. */
    UFUNCTION(BlueprintCallable, Category="NPC") bool InitializeNpc(const FString& SaveJson);
    UFUNCTION(BlueprintCallable, Category="NPC") bool Step(int64 AbsoluteTick);
    UFUNCTION(BlueprintCallable, Category="NPC") bool Consent(int64 RequestTicket, bool bGranted);
    UFUNCTION(BlueprintCallable, Category="NPC") bool Finish(int64 RunningTicket, bool bSuccess, int32 Rating = 0);
    UFUNCTION(BlueprintCallable, Category="NPC") bool Cancel(int64 ActiveTicket);
    UFUNCTION(BlueprintCallable, Category="NPC") bool SetAvailable(const FString& Id, bool bAvailable);
    UFUNCTION(BlueprintCallable, Category="NPC") bool SetFact(const FString& Id, bool bPresent);
    UFUNCTION(BlueprintCallable, Category="NPC") bool SetPriority(const FString& Id, int32 Priority);
    UFUNCTION(BlueprintCallable, Category="NPC") bool AllowRetry(const FString& Id);
    UFUNCTION(BlueprintCallable, Category="NPC") bool Observe(int64 EventId, const FString& Partner, int32 TrustDelta);
    UFUNCTION(BlueprintCallable, Category="NPC") bool ObserveInteraction(int64 EventId, const FString& Partner,
        const FString& Kind, int32 TrustDelta, const FString& Emotion, int32 Intensity, int32 DecayPerTick, const FString& MemoryKey);
    UFUNCTION(BlueprintCallable, Category="NPC") FString CaptureJson() const;

    virtual void TickComponent(float DeltaTime, ELevelTick TickType, FActorComponentTickFunction* TickFunction) override;
    virtual void Deactivate() override;

protected:
    virtual void BeginPlay() override;
    virtual void EndPlay(const EEndPlayReason::Type Reason) override;
    virtual void OnComponentDestroyed(bool bDestroyingHierarchy) override;

private:
    int64 Handle = 0;
    bool bInitializationFailed = false;
    bool bShowingLine = false;
    FString BoundCharacterId;
    FString BoundName;
    int64 Notified = 0;
    TArray<FString> BoundIds;
    bool Apply(NakCommand Command, int64 Number = 0, int32 Value = 0, int32 Rating = 0, const FString& Key = FString());
    void ReadState(const NakState& State);
    void ReleaseNpc();
};
