using UnityEngine;

/// <summary>
/// One Euro filter: removes the shaking of the fingertip without making the saber lag.
/// Slow hand = strong smoothing(mafesh ra3sha). Fast hand = weak smoothing.(mafesh ta25er fel sef)
/// </summary>
public class OneEuroFilter
{
    public float minCutoff; // ha5aby el ra3sha ad eh 3ashan matbansh fel le3ba
    public float beta;  // el smooth bat2el ad eh lama tet7arak basora3a 
    public float dCutoff; // smooth el sora3a 3ashasn el ra3sha matet7asebsh 7araka

    bool initialised; // does filter received its first reading?
    float xPrev, dxPrev; //last smoothed position and the last smoothed speed
    double tPrev; //time of the last readin

 // Constructor: stores the settings
    public OneEuroFilter(float minCutoff, float beta, float dCutoff = 1f)
    {
        this.minCutoff = minCutoff;
        this.beta = beta;
        this.dCutoff = dCutoff;
    }

    static float Alpha(float cutoff, float dt) //3ayzen el sef sare3 ad eh, 3ada wa2t ad eh 
    {
        float tau = 1f / (2f * Mathf.PI * cutoff); // 1/(2*3.14*1.2)
        return 1f / (1f + tau / dt); //dt el wa2t ely maben el sora wa ely ba3deha
    }

    public void Reset() { initialised = false; } //ka2eno baye2ra men el awel 

//bay read el ra3sha wa bet send another numbers ahda ba3d el filter
    public float Filter(float x, double t) //where the camera says your finger is, time of the reading
    {//first reading fa mafesh compare
        if (!initialised)
        {
            initialised = true;
            xPrev = x; dxPrev = 0f; tPrev = t;
            return x;
        }
        float dt = (float)(t - tPrev);
        if (dt <= 1e-5f) return xPrev;
        tPrev = t;

        float dx = (x - xPrev) / dt;
        float edx = dxPrev + Alpha(dCutoff, dt) * (dx - dxPrev);
        dxPrev = edx;

        float cutoff = minCutoff + beta * Mathf.Abs(edx);
        float xf = xPrev + Alpha(cutoff, dt) * (x - xPrev);
        xPrev = xf;
        return xf;
    }
}

// 3ashan tahady el ra3sha fel x wa y ma3 ba3d
public class OneEuroFilter2D
{
    readonly OneEuroFilter fx, fy;
    public OneEuroFilter2D(float minCutoff, float beta, float dCutoff = 1f)
    {
        fx = new OneEuroFilter(minCutoff, beta, dCutoff);
        fy = new OneEuroFilter(minCutoff, beta, dCutoff);
    }
    public void SetParams(float minCutoff, float beta)
    {
        fx.minCutoff = fy.minCutoff = minCutoff;
        fx.beta = fy.beta = beta;
    }
    public void Reset() { fx.Reset(); fy.Reset(); }
    public Vector2 Filter(Vector2 p, double t) { return new Vector2(fx.Filter(p.x, t), fy.Filter(p.y, t)); }
}
